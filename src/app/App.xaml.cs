using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GpuKontrol.Core;
using GpuKontrol.Gpu;
using GpuKontrol.Monitoring;
using GpuKontrol.Osd;
using GpuKontrol.Settings;

namespace GpuKontrol;

public partial class App : Application
{
    public static Logger Log { get; } = new();
    public static AppSettings Settings { get; private set; } = new();
    public static SensorHub Sensors { get; private set; } = null!;
    internal static GameLink Link { get; private set; } = null!;
    public static GpuController Gpu { get; private set; } = null!;
    internal static OsdPublisher OsdOut { get; private set; } = null!;
    internal static Monitoring.MonitorStats Stats { get; private set; } = null!;
    static Mutex? _single;
    static bool _primary;          // ikinci kopya kapanırken ayar dosyasına dokunmaz
    static EventWaitHandle? _showEvent;
    static MainWindow? _window;
    static volatile bool _exiting;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    /// <summary>"Ayarları sıfırla" sonrası, bellekteki eski ayarların kapanışta dosyayı ezmemesi için.</summary>
    public static bool SkipSaveOnExit { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // İkinci kopya açılmak istenince ilk kopyaya haber verilir; ilk pencere öne gelir ve maksimize olur.
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GpuKontrol.Show");
        _single = new Mutex(true, @"Local\GpuKontrol.Single", out bool first);
        if (!first) { _showEvent.Set(); Shutdown(); return; }
        _primary = true;

        DispatcherUnhandledException += (_, a) => { Log.Error("İşlenmeyen hata", a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Ölümcül hata", a.ExceptionObject as Exception);
        Log.Info("Başlatılıyor");

        Settings = AppSettings.Load();
        if (Settings.SeedVersion < 2) { MudossDefaults.Apply(Settings); Settings.Save(); }
        else if (Settings.SeedVersion < MudossDefaults.Version) { MudossDefaults.Migrate(Settings); Settings.Save(); }
        Loc.Set(Settings.Language);
        ApplyTheme();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPrefs;

        Link = new GameLink();
        Sensors = new SensorHub { IntervalMs = Settings.SensorIntervalMs };
        Sensors.Start();
        OsdOut = new OsdPublisher();
        Stats = new Monitoring.MonitorStats(Sensors, Link);

        Gpu = new GpuController
        {
            TempProbe = () => (Sensors.Find(SensorRole.GpuEdgeTemp)?.Value, Sensors.Find(SensorRole.GpuJunctionTemp)?.Value)
        };
        Gpu.Init();   // AMD dışı veya sürücü yoksa InitError dolar; arayüz "desteklenmiyor" gösterir
        // Açılış profili seçili değilse önyükleme görevinin eski kaydı da kapatılır.
        if (Settings.StartupGpuProfile == null && SafeStore.Read("status.ini").GetValueOrDefault("startupEnabled") == "1")
        {
            try { Gpu.SetStartupProfile(null); } catch (Exception ex) { Log.Error("Eski açılış profili temizlenemedi", ex); }
        }
        Gpu.ProfileFailed += (name, reason) => Dispatcher.Invoke(() =>
        {
            var p = Settings.GpuProfiles.FirstOrDefault(x => x.Name == name);
            if (p != null) { p.Disabled = true; p.DisabledReason = reason; Settings.Save(); }
            Ui.Dialog.Show($"{Loc.T("gpu.failed")}\n\n{name}: {reason}", Loc.T("app.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        });
        if (Gpu.TakePreviousFailure() is var (fn, fr) && fn != null)
        {
            var p = Settings.GpuProfiles.FirstOrDefault(x => x.Name == fn);
            if (p != null) { p.Disabled = true; p.DisabledReason = fr; Settings.Save(); }
            Ui.Dialog.Show($"{Loc.T("gpu.failed")}\n\n{fn}: {fr}", Loc.T("app.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        // Ortak belleğe kullanıcı ayarlarını yansıt: FPS sınırlayıcı ve OSD birbirinden bağımsızdır.
        Link.FlatPacing = Settings.LimiterFlatPacing; Link.FpsLimit = Settings.GlobalFpsLimit; Link.LimiterOn = Settings.LimiterEnabled; Link.OsdOn = Settings.OsdEnabled;
        Link.SetExcluded(Settings.ExcludedPrograms);
        VulkanLayer.Set(Settings.LimiterEnabled || Settings.OsdEnabled);   // ilk tur beklenmeden kaydet, eskileri temizle

        var window = new MainWindow();
        _window = window;
        // Küçültülmüş başlangıç: pencere hiç gösterilmez, yalnızca tanıtıcı oluşturulur (tepsi ve kısayollar kurulur).
        if (Settings.StartMinimized) new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        else window.Show();
        new Thread(() =>
        {
            while (!_exiting && _showEvent.WaitOne())
                if (!_exiting) Dispatcher.BeginInvoke(ShowMainMaximized);
        }) { IsBackground = true, Name = "ShowSignal" }.Start();
        Log.Info($"Pencere hazır: {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds:0.0} sn");

        // Görev zamanlayıcı / bekçi işlemleri pencere çizildikten sonra
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (Gpu.Count > 0 && Settings.StartupGpuProfile == Settings.ActiveGpuProfile && Settings.GpuProfiles.FirstOrDefault(x => x.Name == Settings.ActiveGpuProfile) is { Disabled: false, FanMode: FanMode.SoftwareCurve } fan)
                Gpu.StartSoftwareFan(fan);
            _ = StartupApplyAsync();
            // Görev silinmiş (kaldır/yeniden kur) veya exe taşınmış olabilir: her açılışta yenilenir.
            if (Settings.StartWithWindows)
                Task.Run(() => { var r = StartupTask.Set(true); if (r != "OK") Log.Warn("Başlangıç görevi oluşturulamadı: " + r); });
        }));
    }

    /// <summary>
    /// Afterburner gibi: açılış profili ayarlıysa uygular (önyükleme görevi uygulamadıysa) ve yazılımsal fan eğrisini başlatır.
    /// Önyükleme görevi (20 sn gecikmeli + 90 sn izleme) bitmeden araya girmemek için açılıştan ~150 sn sonrasına kadar bekler.
    /// </summary>
    static async Task StartupApplyAsync()
    {
        try
        {
            if (Settings.StartupGpuProfile is not string name || Gpu.Count == 0) return;
            var p = Settings.GpuProfiles.FirstOrDefault(x => x.Name == name);
            if (p == null || p.Disabled) return;
            var r = Gpu.EnableStartup(p);
            if (!r.Success) { Log.Warn("Açılış profili ayarlanamadı: " + r.Message); return; }
            long wait = 150_000 - Environment.TickCount64; if (wait > 0) await Task.Delay((int)wait);
            if (SafeStore.Read("status.ini").GetValueOrDefault("bootPending") == "1") await Task.Delay(100_000);
            if (p.Disabled) return;                                    // bu arada başarısız olduysa dokunma
            if (Gpu.Matches(p)) Gpu.StartSoftwareFan(p);
            else { var res = await Gpu.ApplyAsync(p); Log.Info("Açılış uygulaması: " + res.Message); }
        }
        catch (Exception e) { Log.Error("Açılış profili", e); }
    }

    /// <summary>İkinci kopya isteği: pencereyi tepsi/ikon durumundan çıkarır, öne getirir ve maksimize eder.</summary>
    static void ShowMainMaximized()
    {
        var w = _window;
        if (w == null) return;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.WindowState = WindowState.Maximized;
        w.Activate();
        bool top = w.Topmost; w.Topmost = true; w.Topmost = top;   // başka pencerenin altında kalmasın
        var h = new WindowInteropHelper(w).Handle;
        if (h != IntPtr.Zero) SetForegroundWindow(h);
    }

    /// <summary>Koyu tema varsayılan; vurgu rengi Windows sistem vurgusundan gelir.</summary>
    /// <summary>Windows'un vurgu rengi (kayıt defteri); okunamazsa DWM cam rengi.</summary>
    static Color SystemAccent()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int v) { uint u = (uint)v; return Color.FromRgb((byte)(u & 0xFF), (byte)((u >> 8) & 0xFF), (byte)((u >> 16) & 0xFF)); }   // ABGR
        }
        catch { }
        var g = SystemParameters.WindowGlassColor; return Color.FromRgb(g.R, g.G, g.B);
    }

    public static bool IsWin11Style => Settings.ThemeStyle == "win11" || (Settings.ThemeStyle != "win10" && Environment.OSVersion.Version.Build >= 22000);

    /// <summary>Koyu tema; vurgu rengi sistemden; köşe biçimi Windows 10 (keskin) / Windows 11 (yumuşak).</summary>
    public static void ApplyTheme()
    {
        var accent = SystemAccent();
        double lum = accent.R * 0.299 + accent.G * 0.587 + accent.B * 0.114;
        if (lum > 190) accent = Color.FromRgb((byte)(accent.R * 0.75), (byte)(accent.G * 0.75), (byte)(accent.B * 0.75));        // çok açık: koyulaştır
        else if (lum < 70) accent = Color.FromRgb((byte)(accent.R + (255 - accent.R) * 0.3), (byte)(accent.G + (255 - accent.G) * 0.3), (byte)(accent.B + (255 - accent.B) * 0.3));
        void Brush(string key, Color c) { var b = new SolidColorBrush(c); b.Freeze(); Current.Resources[key] = b; }
        Brush("Accent", accent);
        Brush("Bg", Color.FromRgb(0x0F, 0x11, 0x15)); Brush("Panel", Color.FromRgb(0x17, 0x1A, 0x21));
        Brush("PanelHi", Color.FromRgb(0x22, 0x27, 0x33)); Brush("Border", Color.FromRgb(0x2A, 0x30, 0x40));
        Brush("PanelDeep", Color.FromRgb(0x11, 0x14, 0x1A)); Brush("Border2", Color.FromRgb(0x36, 0x3D, 0x4E));
        var grad = new LinearGradientBrush(Color.FromRgb(0x20, 0x24, 0x2E), Color.FromRgb(0x14, 0x17, 0x1E), 90); grad.Freeze(); Current.Resources["PanelGrad"] = grad;
        Brush("Fg", Color.FromRgb(0xF2, 0xF4, 0xF8)); Brush("FgDim", Color.FromRgb(0x8B, 0x93, 0xA7));
        Brush("Ok", Color.FromRgb(0x3F, 0xD0, 0x8A)); Brush("Warn", Color.FromRgb(0xF5, 0xB0, 0x3A)); Brush("Danger", Color.FromRgb(0xF2, 0x5A, 0x5A));
        // Kategori renkleri (pano, izleme ve OSD'de ortak): GPU kırmızı, CPU mavi, RAM mor, FPS yeşil
        Brush("CatGpu", Color.FromRgb(0xFF, 0x5A, 0x5F)); Brush("CatCpu", Color.FromRgb(0x4D, 0xA3, 0xFF));
        Brush("CatRam", Color.FromRgb(0xB0, 0x7C, 0xFF)); Brush("CatFps", Color.FromRgb(0x3F, 0xD0, 0x8A)); Brush("CatTime", Color.FromRgb(0xD0, 0xD4, 0xDC));
        bool w11 = IsWin11Style;
        void R(string k, double v) => Current.Resources[k] = new CornerRadius(v);
        R("RadiusXs", w11 ? 2 : 0); R("RadiusSm", w11 ? 6 : 0); R("RadiusMd", w11 ? 8 : 0); R("RadiusLg", w11 ? 12 : 0); R("RadiusPill", w11 ? 11 : 0);
        Current.Resources["RoundCaps"] = w11;
    }

    static void OnSystemPrefs(object? s, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    { if (e.Category is Microsoft.Win32.UserPreferenceCategory.Color or Microsoft.Win32.UserPreferenceCategory.General) Current?.Dispatcher.BeginInvoke(ApplyTheme); }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_primary) { base.OnExit(e); return; }   // ikinci kopyanın _showEvent.Set'i ilk kopyaya gitti; başka iş yapılmaz
        _exiting = true; _showEvent?.Set();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPrefs;
        // Uygulama kapanınca oyunda takılı kalmasın: OSD ve FPS sınırlayıcı kapatılır (ayarlar değişmez).
        if (Link != null) { Link.OsdOn = false; Link.LimiterOn = false; }
        try { Gpu?.StopSoftwareFan(true); if (!SkipSaveOnExit) Settings?.Save(); Sensors?.Dispose(); OsdOut?.Dispose(); Link?.Dispose(); Gpu?.Shutdown(); } catch (Exception ex) { Log.Error("Kapanış", ex); }
        base.OnExit(e);
    }
}
