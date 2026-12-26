using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GpuKontrol.Core;
using GpuKontrol.Gpu;
using GpuKontrol.Monitoring;
using GpuKontrol.Osd;

namespace GpuKontrol;

/// <summary>
/// Komuta Merkezi (ana ekran): üstte kart/CPU bilgisi ve profil rozetleri, ortada GPU ve CPU saat kadranları,
/// altta ayar paneli ve donanım telemetrisi. Tüm pencereyi kullanır, aşağı uzamaz.
/// Her kontrol gerçek donanıma gider; desteklenmeyenler açıkça belirtilir.
/// </summary>
public sealed class GpuPage : UserControl
{
    readonly Grid _root = new();
    Ui.DialGauge _gpuDial = new("CatGpu"), _cpuDial = new("CatCpu");
    TextBlock _gpuBig = new(), _gpuSub = new(), _cpuBig = new(), _cpuSub = new();
    Button? _apply;
    bool _named;
    static bool Tr => Loc.Lang == "tr";
    static CultureInfo Cu => CultureInfo.GetCultureInfo(Tr ? "tr-TR" : "en-US");
    static string Up(string s) => s.ToUpper(Cu);

    public GpuPage()
    {
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _root.RowDefinitions.Add(new RowDefinition());
        // Diğer sayfalarla aynı başlık yüksekliği: içerik her sayfada aynı hizadan başlar
        var page = new DockPanel();
        var header = Ui.Ui.PageHeader(Loc.T("app.title"), Tr ? "GPU ve CPU durumu, ayarlar ve profiller" : "GPU and CPU status, tuning and profiles");
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header); page.Children.Add(_root); Content = page; Build();
        SizeChanged += (_, _) => { _gpuDial.Width = _gpuDial.Height = _cpuDial.Width = _cpuDial.Height = DialSize(ActualHeight); };
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; t.Tick += (_, _) =>
        {
            if (!IsVisible) return;
            if (!_named && HasCpu()) Build();      // sensörler hazır olunca kart/CPU adı yazılır
            UpdateCluster();
        };
        Loaded += (_, _) => t.Start(); Unloaded += (_, _) => t.Stop();      // sayfa ekranda değilken çalışmaz
    }

    static double DialSize(double pageHeight) => pageHeight > 0 ? Math.Clamp(pageHeight * 0.15, 80, 130) : 110;

    static bool HasCpu() => App.Sensors.Sensors.Any(s => s.Role == SensorRole.CpuUsage);

    static GpuProfile Active()
    {
        var s = App.Settings;
        if (s.GpuProfiles.Count == 0) s.GpuProfiles.Add(new GpuProfile { Name = Tr ? "Profil 1" : "Profile 1" });
        var p = s.GpuProfiles.FirstOrDefault(x => x.Name == s.ActiveGpuProfile) ?? s.GpuProfiles[0];
        s.ActiveGpuProfile = p.Name; return p;
    }

    /// <summary>AMD Adrenalin sürümü (kayıt defterinden, varsa).</summary>
    static string? DriverVersion()
    {
        try { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\AMD\CN"); return k?.GetValue("RadeonSoftwareVersion") as string; } catch { return null; }
    }

    void Build()
    {
        _root.Children.Clear();
        _named = HasCpu();
        bool amd = App.Gpu.Count > 0; var p = amd ? Active() : null; if (p != null) p.Gpu = Math.Clamp(p.Gpu, 0, App.Gpu.Count - 1);

        // ---------- Üst çubuk ----------
        string gpuName = amd ? App.Gpu.Caps[p!.Gpu].Name : App.Sensors.Sensors.FirstOrDefault(s => s.Role == SensorRole.GpuCoreClock)?.Hardware ?? "—";
        string cpuName = App.Sensors.Sensors.FirstOrDefault(s => s.Role is SensorRole.CpuUsage or SensorRole.CpuTemp)?.Hardware ?? "—";
        var pillText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        void Part(string k, string v) { pillText.Inlines.Add(new System.Windows.Documents.Run(k + ": ") { Foreground = Ui.Ui.B("FgDim") }); pillText.Inlines.Add(new System.Windows.Documents.Run(v) { Foreground = Ui.Ui.B("Fg") }); }
        Part("GPU", gpuName); pillText.Inlines.Add(new System.Windows.Documents.Run("   •   ") { Foreground = Ui.Ui.B("FgDim") });
        Part("CPU", cpuName); if (DriverVersion() is string dv) { pillText.Inlines.Add(new System.Windows.Documents.Run("   •   ") { Foreground = Ui.Ui.B("FgDim") }); Part(Tr ? "SÜRÜCÜ" : "DRIVER", dv); }
        var pill = Ui.Ui.Round(new Border { Child = pillText, Background = Ui.Ui.B("PanelDeep"), BorderBrush = Ui.Ui.B("Border2"), BorderThickness = new Thickness(1), Padding = new Thickness(14, 7, 14, 7), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Ui.Ui.Gap, 0) }, "RadiusLg");

        var rightItems = new List<UIElement>();
        if (amd)
        {
            var profs = App.Settings.GpuProfiles; int shown = Math.Min(5, profs.Count);
            for (int i = 0; i < shown; i++) { var target = profs[i]; rightItems.Add(Chip((i + 1).ToString(), target.Name, target == p, () => { App.Settings.ActiveGpuProfile = target.Name; App.Settings.Save(); Build(); })); }
            if (profs.Count < 5) rightItems.Add(Chip("+", Tr ? "Yeni profil (kopya)" : "New profile (copy)", false, () => { var np = Clone(p!); np.Name = Unique(p!.Name); App.Settings.GpuProfiles.Add(np); App.Settings.ActiveGpuProfile = np.Name; App.Settings.Save(); Build(); }));
            _apply = Ui.Ui.Btn(Up(Loc.T("common.apply")), async () => await DoApply(p!)); _apply.Style = (Style)Application.Current.FindResource("Primary");
            var reset = Ui.Ui.Btn(Up(Loc.T("common.reset")), () => { App.Gpu.ResetToDefaults(p!.Gpu); Build(); });
            rightItems.Add(_apply); rightItems.Add(reset);
        }
        var right = Ui.Ui.Row(rightItems.ToArray());
        right.HorizontalAlignment = HorizontalAlignment.Right; right.VerticalAlignment = VerticalAlignment.Center; right.Margin = new Thickness(0);
        var top = new Grid { Margin = new Thickness(0, 0, 0, Ui.Ui.Gap) };
        top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(right, 1); top.Children.Add(pill); top.Children.Add(right); Grid.SetRow(top, 0); _root.Children.Add(top);

        // ---------- Merkez: GPU / CPU saat kadranları ----------
        _gpuDial = new Ui.DialGauge("CatGpu"); _cpuDial = new Ui.DialGauge("CatCpu");
        TextBlock Big() => Ui.Ui.Text("—", 28, false, true);
        _gpuBig = Big(); _cpuBig = Big(); _gpuSub = Ui.Ui.Text("", 13); _cpuSub = Ui.Ui.Text("", 13);
        _gpuSub.Foreground = Ui.Ui.B("CatGpu"); _cpuSub.Foreground = Ui.Ui.B("CatCpu");
        UIElement Side(Ui.DialGauge dial, string key, string title, TextBlock big, TextBlock sub)
        {
            var label = Ui.Ui.Text(Up(title), 13, false, true); label.Foreground = Ui.Ui.B(key);
            var unit = Ui.Ui.Text("MHz", 14, true); unit.Margin = new Thickness(6, 0, 0, 5); unit.VerticalAlignment = VerticalAlignment.Bottom;
            var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(big); line.Children.Add(unit);
            dial.Width = dial.Height = DialSize(ActualHeight);
            foreach (var e in new FrameworkElement[] { label, dial, line, sub }) e.HorizontalAlignment = HorizontalAlignment.Center;
            return Ui.Ui.Col(label, dial, line, sub);
        }
        var cluster = new Grid();
        cluster.ColumnDefinitions.Add(new ColumnDefinition()); cluster.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); cluster.ColumnDefinitions.Add(new ColumnDefinition());
        var gside = Side(_gpuDial, "CatGpu", Tr ? "GPU saat" : "GPU clock", _gpuBig, _gpuSub); var cside = Side(_cpuDial, "CatCpu", Tr ? "CPU saat" : "CPU clock", _cpuBig, _cpuSub);
        var divider = new Border { Width = 1, Background = Ui.Ui.B("Border2"), Margin = new Thickness(8, 6, 8, 6) };      // GPU | CPU ayracı
        Grid.SetColumn(divider, 1); Grid.SetColumn(cside, 2); cluster.Children.Add(gside); cluster.Children.Add(divider); cluster.Children.Add(cside);
        var clusterFrame = Ui.Ui.Frame(cluster); clusterFrame.Margin = new Thickness(0, 0, 0, Ui.Ui.Gap);

        // ---------- Solda ayar paneli; sağda kadranlar, altında telemetri (eşit sütunlar, aynı hiza) ----------
        var panels = new Grid();
        panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 480 });
        panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Ui.Ui.Gap) });
        panels.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 480 });
        var tuning = BuildTuning(p); tuning.Margin = new Thickness(0, 0, 0, Ui.Ui.Gap);
        var fps = new FpsPanel(); Grid.SetRow(fps, 1);
        var leftSide = new Grid(); leftSide.RowDefinitions.Add(new RowDefinition()); leftSide.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftSide.Children.Add(tuning); leftSide.Children.Add(fps);
        var tele = new TelemetryPanel(); Grid.SetRow(tele, 1);
        var rightSide = new Grid(); rightSide.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); rightSide.RowDefinitions.Add(new RowDefinition());
        rightSide.Children.Add(clusterFrame); rightSide.Children.Add(tele); Grid.SetColumn(rightSide, 2);
        if (p == null) tuning.Visibility = Visibility.Collapsed;
        panels.Children.Add(leftSide); panels.Children.Add(rightSide); Grid.SetRow(panels, 1); _root.Children.Add(panels);
        UpdateCluster();
    }

    UIElement Chip(string text, string tip, bool selected, Action click)
    {
        var t = Ui.Ui.Text(text, 14, false, true); t.HorizontalAlignment = HorizontalAlignment.Center;
        var b = Ui.Ui.Round(new Border { Child = t, MinWidth = 36, Height = 32, Padding = new Thickness(8, 0, 8, 0), Cursor = Cursors.Hand, ToolTip = tip,
            Background = selected ? Ui.Ui.B("PanelHi") : Ui.Ui.B("PanelDeep"), BorderBrush = selected ? Ui.Ui.B("Accent") : Ui.Ui.B("Border"), BorderThickness = new Thickness(1) }, "RadiusMd");
        t.VerticalAlignment = VerticalAlignment.Center; b.MouseLeftButtonUp += (_, _) => click(); return b;
    }

    void UpdateCluster()
    {
        double? V(OsdStat s) => App.Stats.Get(s).Value;
        string F(double? v, string fmt, string unit, bool pre = false) => v is double x ? (pre ? unit + x.ToString(fmt, CultureInfo.InvariantCulture) : x.ToString(fmt, CultureInfo.InvariantCulture) + unit) : "";
        string Join(params string[] parts) => string.Join("  •  ", parts.Where(x => x.Length > 0));
        _gpuBig.Text = V(OsdStat.GpuClock) is double g ? g.ToString("0") : "—"; _cpuBig.Text = V(OsdStat.CpuFreq) is double c ? c.ToString("0") : "—";
        _gpuDial.Show(V(OsdStat.GpuClock), StatScale.MaxFor(OsdStat.GpuClock, App.Stats.Get(OsdStat.GpuClock))); _cpuDial.Show(V(OsdStat.CpuFreq), StatScale.MaxFor(OsdStat.CpuFreq, App.Stats.Get(OsdStat.CpuFreq)));
        _gpuSub.Text = Join(F(V(OsdStat.GpuTemp), "0", "°C"), F(V(OsdStat.GpuPower), "0", "W"), F(V(OsdStat.GpuVoltage), "0.00", "V"));
        _cpuSub.Text = Join(F(V(OsdStat.CpuTemp), "0", "°C"), F(V(OsdStat.CpuPower), "0", "W"), F(V(OsdStat.CpuUsage), "0", "%"));
    }

    // ---------------- Ayar paneli ----------------
    FrameworkElement BuildTuning(GpuProfile? p)
    {
        var rows = new StackPanel();
        UIElement Div() => new Border { Height = 1, Background = Ui.Ui.B("Border"), Margin = new Thickness(0, 4, 0, 4), Opacity = 0.6 };
        if (p == null) return new Border();
        var c = App.Gpu.Caps[p.Gpu]; var cur = App.Gpu.CurrentValues(p.Gpu); var def = App.Gpu.DefaultValues(p.Gpu);
        if (p.Disabled)
        {
            rows.Children.Add(Ui.Ui.SettingRow((Tr ? "Profil devre dışı: " : "Profile disabled: ") + p.DisabledReason, null, Ui.Ui.Btn(Tr ? "Etkinleştir" : "Enable", () => { p.Disabled = false; p.DisabledReason = null; App.Settings.Save(); Build(); })));
            rows.Children.Add(Div());
        }
        void Add(UIElement e) { rows.Children.Add(e); rows.Children.Add(Div()); }
        if (c.Nvidia != 0) rows.Children.Add(Ui.Ui.Text(Tr ? "NVIDIA ayarları deneysel: gerçek kartta denenmedi. Saatler ofsettir; küçük değerlerle başlayın." : "NVIDIA controls are experimental and untested on real hardware. Clocks are offsets; start small.", 12, true));
        if (c.Gfx != 0 && c.Nvidia == 0) Add(SliderRow("\uE945", Tr ? "Çekirdek voltajı" : "Core voltage", p.Voltage, c.VoltLo, c.VoltHi, cur?.Voltage, def?.Voltage, "mV", v => p.Voltage = v));
        if (c.Power != 0) Add(SliderRow("\uE7E8", Tr ? "Güç limiti" : "Power limit", p.PowerLimit, c.PowerLo, c.PowerHi, cur?.Power, def?.Power, "%", v => p.PowerLimit = v));
        if (c.Gfx != 0)
        {
            Add(SliderRow("\uE916", c.Nvidia != 0 ? (Tr ? "Çekirdek ofset" : "Core offset") : (Tr ? "Çekirdek maks" : "Core max"), p.MaxClock, c.MaxClockLo, c.MaxClockHi, cur?.MaxClock, def?.MaxClock, "MHz", v => p.MaxClock = v));
            if (c.Nvidia == 0) Add(SliderRow("\uE916", Tr ? "Çekirdek min" : "Core min", p.MinClock, c.MinClockLo, c.MinClockHi, cur?.MinClock, def?.MinClock, "MHz", v => p.MinClock = v));
        }
        if (c.Vram != 0) Add(SliderRow("\uE9E9", c.Nvidia != 0 ? (Tr ? "Bellek ofset" : "Memory offset") : (Tr ? "Bellek saat" : "Memory clock"), p.VramClock, c.VramLo, c.VramHi, cur?.Vram, def?.Vram, "MHz", v => p.VramClock = v));
        if (c.Temp != 0) Add(SliderRow("\uE9CA", Tr ? "Sıcaklık limiti" : "Temp limit", p.TempLimit, c.TempLo, c.TempHi, null, null, "°C", v => p.TempLimit = v));
        if (c.Lock != 0) Add(SliderRow("\uE916", Tr ? "Saat tavanı" : "Clock ceiling", p.LockClock, c.LockLo, c.LockHi, c.LockHi, c.LockHi, "MHz", v => p.LockClock = v));
        if (c.Fan != 0) rows.Children.Add(FanBlock(p, c));

        var dock = new DockPanel(); var head = Ui.Ui.Heading(Tr ? "Ayar ve overclock" : "Tuning & overclocking");
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head); // satırlar üstte; fan eğrisi alttaki boşluğun tamamını kaplar, sığmazsa panel kaydırılır
        var body = new Grid(); body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); body.RowDefinitions.Add(new RowDefinition());
        body.Children.Add(rows);
        if (c.Fan != 0 && p.FanMode == FanMode.SoftwareCurve)
        {
            var curve = new Ui.FanCurveEditor(p.FanCurve, c, () => { App.Settings.Save(); if (!p.Disabled) App.Gpu.StartSoftwareFan(p); });
            Grid.SetRow(curve, 1); body.Children.Add(curve);
        }
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        body.SetBinding(MinHeightProperty, new System.Windows.Data.Binding(nameof(ScrollViewer.ViewportHeight)) { Source = scroll });
        dock.Children.Add(new Ui.ScrollHint(scroll, "PanelGrad"));
        return Ui.Ui.Frame(dock);
    }

    UIElement FanBlock(GpuProfile p, GkCaps c)
    {
        if (p.FanMode != FanMode.Auto) p.FanMode = FanMode.SoftwareCurve;      // eski "Manuel" / "donanım eğrisi" profilleri
        if (p.FanCurve.Count < 2) p.FanCurve = new() { new(40, 20), new(50, 40), new(60, 50), new(65, 60), new(68, 65), new(70, 100) };
        var names = Tr ? new[] { "Otomatik", "Manuel eğri" } : new[] { "Auto", "Manual curve" };
        var head = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) }); head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) }); head.ColumnDefinitions.Add(new ColumnDefinition());
        var combo = Ui.Ui.Combo(names, names[p.FanMode == FanMode.Auto ? 0 : 1], v =>
        {
            p.FanMode = v == names[0] ? FanMode.Auto : FanMode.SoftwareCurve; App.Settings.Save();
            // fan seçimi hemen uygulanır, "Uygula" gerekmez
            if (p.FanMode == FanMode.Auto) App.Gpu.SetAutoFan(p.Gpu); else if (!p.Disabled) App.Gpu.StartSoftwareFan(p);
            Build();
        }, 190);
        var zr = c.ZeroRpm != 0 ? Ui.Ui.Check("Zero RPM", p.ZeroRpm ?? true, v => { p.ZeroRpm = v; App.Settings.Save(); }) : null;
        var right = zr != null ? Ui.Ui.Row(combo, zr) : Ui.Ui.Row(combo); right.Margin = new Thickness(0);
        var icon = FanIcon(); var lab = Ui.Ui.Text(Up(Tr ? "Fan hızı" : "Fan speed"), 12, true);
        lab.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(lab, 1); Grid.SetColumn(right, 2); head.Children.Add(icon); head.Children.Add(lab); head.Children.Add(right);
        var col = Ui.Ui.Col(head);
        return col;
    }

    /// <summary>Rüzgâr üfleyen fan simgesi.</summary>
    static FrameworkElement FanIcon()
    {
        var g = new Grid { Width = 26, Height = 16 };
        g.Children.Add(new System.Windows.Shapes.Path { Fill = Ui.Ui.B("FgDim"), Data = Geometry.Parse("M8,8 C5,6 5,1 8,1 C11,1 10,6 8,8 Z M8,8 C10,5 15,5 15,8 C15,11 10,10 8,8 Z M8,8 C11,10 11,15 8,15 C5,15 6,10 8,8 Z M8,8 C6,11 1,11 1,8 C1,5 6,6 8,8 Z") });
        g.Children.Add(new System.Windows.Shapes.Path { Stroke = Ui.Ui.B("FgDim"), StrokeThickness = 1.4, Data = Geometry.Parse("M17,4 H22 C25,4 24,1 22,2 M17,8 H25 M17,12 H22 C25,12 24,15 22,14") });
        return new Viewbox { Child = g, Width = 19, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>Satır: [simge] [ETİKET] [kaydırıcı] [değer kutusu] [birim] [varsayılana dön]. Değer boş (varsayılan) ise kutu soluk görünür.</summary>
    static UIElement SliderRow(string icon, string label, int? value, int lo, int hi, int? now, int? def, string unit, Action<int?> set)
    {
        int start = Math.Clamp(value ?? now ?? lo, lo, hi); bool isSet = value != null, internalSet = false;
        var box = new TextBox { Text = start.ToString(), Width = 76, MinHeight = 30, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(10, 0, 6, 0) };
        var sl = new Slider { Minimum = lo, Maximum = hi, Value = start, SmallChange = 1, LargeChange = Math.Max(1, (hi - lo) / 20), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), ToolTip = $"{lo} – {hi}" };
        void Paint() => box.Foreground = Ui.Ui.B(isSet ? "Fg" : "FgDim");
        void Put(int v) { internalSet = true; sl.Value = v; internalSet = false; box.Text = v.ToString(); }
        sl.ValueChanged += (_, e) => { if (internalSet) return; int v = (int)Math.Round(e.NewValue); box.Text = v.ToString(); isSet = true; set(v); App.Settings.Save(); Paint(); };
        void Commit() { if (int.TryParse(box.Text, out var v)) { v = Math.Clamp(v, lo, hi); Put(v); isSet = true; set(v); App.Settings.Save(); } else box.Text = ((int)sl.Value).ToString(); Paint(); }
        box.LostFocus += (_, _) => Commit(); box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        var reset = Ui.Ui.IconBtn("\uE7A7", () => { Put(Math.Clamp(def ?? now ?? lo, lo, hi)); isSet = false; set(null); App.Settings.Save(); Paint(); }, Tr ? "Varsayılana dön" : "Reset to default");
        Paint();
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        foreach (var w in new[] { new GridLength(30), new GridLength(130), new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(34), GridLength.Auto }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        UIElement[] cells = { icon.Length > 0 ? Ui.Ui.Icon(icon, 15, "FgDim") : new Border(), Ui.Ui.Text(Up(label), 12, true), sl, box, Ui.Ui.Text(unit, 11, true), reset };
        for (int i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); if (cells[i] is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center; g.Children.Add(cells[i]); }
        return g;
    }

    async Task DoApply(GpuProfile p)
    {
        _apply!.IsEnabled = false;
        App.Settings.Save();
        var r = await App.Gpu.ApplyAsync(p);
        if (r.Success && App.Settings.StartupGpuProfile == p.Name) App.Gpu.EnableStartup(p);     // açılış dosyasını güncel tut
        if (!r.Success) { App.Settings.Save(); Build(); } else _apply.IsEnabled = true;
    }

    static GpuProfile Clone(GpuProfile p) => System.Text.Json.JsonSerializer.Deserialize<GpuProfile>(System.Text.Json.JsonSerializer.Serialize(p))!;
    static string Unique(string b) { string n = b + " 2"; int k = 3; while (App.Settings.GpuProfiles.Any(x => x.Name == n)) n = $"{b} {k++}"; return n; }
}
