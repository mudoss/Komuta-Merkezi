namespace GpuKontrol.Core;

/// <summary>Kısayol tuşları, tepsi menüsü ve arayüzün ortak kullandığı anahtarlar. OSD ve FPS sınırlayıcı birbirinden bağımsızdır.</summary>
public static class Actions
{
    public static event Action? StateChanged;
    public static void Notify() => StateChanged?.Invoke();
    static void Commit() { App.Settings.Save(); StateChanged?.Invoke(); }

    public static void SetOsd(bool on) { App.Settings.OsdEnabled = on; App.Link.OsdOn = on; Commit(); }
    public static void SetLimiter(bool on) { App.Settings.LimiterEnabled = on; App.Link.LimiterOn = on; Commit(); }
    public static void SetFpsLimit(double fps) { App.Settings.GlobalFpsLimit = fps; App.Link.FpsLimit = fps; Commit(); }

    public static void NextOsdLayout()
    {
        var l = App.Settings.OsdLayouts; if (l.Count < 2) return;
        App.Settings.ActiveOsdLayout = l[(l.FindIndex(x => x.Name == App.Settings.ActiveOsdLayout) + 1) % l.Count].Name; Commit();
    }
    public static void Run(string name)
    {
        switch (name)
        {
            case "ToggleOsd": SetOsd(!App.Settings.OsdEnabled); break;
            case "ToggleLimiter": SetLimiter(!App.Settings.LimiterEnabled); break;
            case "NextOsdLayout": NextOsdLayout(); break;
        }
    }
}
