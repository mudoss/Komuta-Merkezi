using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GpuKontrol.Core;

/// <summary>
/// Oyuna bağlanma: OSD veya sınırlayıcı açıkken kendiliğinden; elle bağlanma Ayarlar sayfasındadır. Anti-cheat denetimi GkInjector içinde yapılır.
/// </summary>
internal static class GameAttach
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr m, ref MonitorInfo i);
    [DllImport("kernel32.dll")] static extern bool IsWow64Process(IntPtr h, out bool wow);

    // 3D kullanan ama oyun olmayan programlara dokunulmaz. cs2/csgo: VAC anti-cheat yukarıdaki denetimde görünmez.
    static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
        { "explorer", "chrome", "msedge", "firefox", "opera", "brave", "vlc", "mpv", "mpc-hc64", "PotPlayerMini64", "ApplicationFrameHost", "SearchHost",
          "StartMenuExperienceHost", "steam", "steamwebhelper", "EpicGamesLauncher", "Discord", "obs64", "obs32", "WINWORD", "EXCEL", "POWERPNT",
          "RadeonSoftware", "devenv", "WindowsTerminal", "cs2", "csgo" };
    static readonly string[] Graphics = { "d3d9.dll", "d3d10.dll", "d3d11.dll", "d3d12.dll", "opengl32.dll" };
    static bool Tr => Loc.Lang == "tr";
    static readonly HashSet<int> Done = new();
    // Geçici hata (oyun henüz hazır değil, zaman aşımı) olursa 10 sn arayla en çok 3 kez denenir.
    const int MaxTries = 3, RetryMs = 10_000;
    static readonly Dictionary<int, (int Tries, long NotBefore)> Failed = new();
    static Timer? _timer; static int _last, _busy;

    /// <summary>RivaTuner gibi: OSD veya sınırlayıcı açıkken öne gelen 3D uygulamaya kendiliğinden bağlanır.</summary>
    public static void Start() => _timer ??= new Timer(_ => Tick(), null, 2000, 2000);

    static void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            bool want = App.Settings.LimiterEnabled || App.Settings.OsdEnabled;
            if (want != VulkanLayer.IsEnabled) VulkanLayer.Set(want);      // Vulkan oyunları için katman da kendiliğinden
            var h = GetForegroundWindow(); GetWindowThreadProcessId(h, out int pid);
            bool stable = pid == _last; _last = pid;                        // iki tur önde kalmalı (oyun yüklensin)
            if (!want || !stable || pid == 0 || pid == Environment.ProcessId || Done.Contains(pid)) return;
            if (!GetWindowRect(h, out var r) || r.R - r.L < 640 || r.B - r.T < 400) return;
            if (IsExcluded(pid)) return;                                    // listeden çıkarılınca yeniden denenebilsin diye Done'a eklenmez
            var failed = Failed.GetValueOrDefault(pid);
            if (Environment.TickCount64 < failed.NotBefore || !IsGame(pid)) return;   // 3D kitaplığı henüz yoksa sonra yine bakılır
            string result = Attach(pid, out int code);
            int tries = failed.Tries + 1;
            App.Log.Info($"Kendiliğinden bağlanma (PID {pid}, deneme {tries}): {result}");
            // 0: bağlandı; 3 (anti-cheat) ve 4 (mimari) yeniden denemeyle değişmez.
            if (code is 0 or 3 or 4 || tries >= MaxTries) { Done.Add(pid); Failed.Remove(pid); }
            else Failed[pid] = (tries, Environment.TickCount64 + RetryMs);
        }
        catch (Exception e) { App.Log.Warn("Oyun algılama: " + e.Message); }
        finally { Volatile.Write(ref _busy, 0); }
    }

    static bool IsGame(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            if (Skip.Contains(p.ProcessName) || p.MainModule?.FileName is not string exe) return false;
            if (exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) return false;
            if (File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "chrome_100_percent.pak"))) return false;      // Chromium/Electron uygulaması
            var mods = p.Modules.Cast<ProcessModule>().Select(m => m.ModuleName.ToLowerInvariant()).ToList();
            return !mods.Any(m => m.StartsWith("wpfgfx")) && mods.Any(Graphics.Contains);                             // WPF programları oyun değil
        }
        catch { return false; }      // korumalı işlem: dokunma
    }

    static bool IsExcluded(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            string exe = p.ProcessName + ".exe";
            return App.Settings.ExcludedPrograms.Contains(exe, StringComparer.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static string Attach(int pid) =>
        IsExcluded(pid) ? (Tr ? "Bu program hariç tutulanlar listesinde." : "This program is on the excluded list.") : Attach(pid, out _);

    /// <summary>code: GkInjector çıkış kodu; -1 zaman aşımı veya beklenmeyen hata.</summary>
    static string Attach(int pid, out int code)
    {
        code = -1;
        try
        {
            using var proc = Process.GetProcessById(pid);
            IsWow64Process(proc.Handle, out bool is32);
            string a = is32 ? "32" : "64", dir = Path.Combine(AppContext.BaseDirectory, "Hook");
            var psi = new ProcessStartInfo(Path.Combine(dir, $"GkInjector{a}.exe")) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add(pid.ToString()); psi.ArgumentList.Add(Path.Combine(dir, $"GkHook{a}.dll"));
            using var inj = Process.Start(psi)!;
            if (!inj.WaitForExit(15000)) return Tr ? "Bağlanma zaman aşımına uğradı." : "Attach timed out.";
            code = inj.ExitCode;
            return code switch
            {
                0 => Tr ? "Bağlandı." : "Attached.",
                3 => Tr ? "Anti-cheat tespit edildi; bağlanılmadı." : "Anti-cheat detected; not attached.",
                2 => Tr ? "İşleme erişilemedi." : "Cannot access the process.",
                4 => Tr ? "İşlem mimarisi uyuşmadı." : "Process architecture mismatch.",
                _ => Tr ? "Yükleme başarısız." : "Load failed."
            };
        }
        catch (Exception e) { App.Log.Error("Bağlanma", e); return e.Message; }
    }
}
