using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GpuKontrol.Core;
using GpuKontrol.Monitoring;
using GpuKontrol.Osd;

namespace GpuKontrol;

/// <summary>Ana pencere: üstte sayfa alanı, altta simgeli gezinme çubuğu ve durum satırı (Afterburner tarzı).</summary>
public sealed class MainWindow : Window
{
    sealed record Page(string Key, string Glyph, Func<UIElement> Make);
    sealed class NavItem { public required Border Root; public required Border Bar; public required TextBlock Label; public required SolidColorBrush Back; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    readonly ContentControl _host = new();
    readonly Dictionary<string, Page> _pages = new();
    readonly Dictionary<string, UIElement> _cache = new();
    readonly Dictionary<string, NavItem> _nav = new();
    Ui.Shell? _shell; OsdService? _osd; bool _exiting; string _current = "gpu";

    static readonly Color Selected = Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), Hover = Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF);

    public MainWindow()
    {
        Title = Loc.T("app.title"); Width = 1360; Height = 860; MinWidth = 1180; MinHeight = 720;
        Background = Ui.Ui.B("Bg"); Foreground = Ui.Ui.B("Fg"); FontFamily = new FontFamily("Segoe UI"); UseLayoutRounding = true;
        _pages["gpu"] = new("nav.gpu", "\uE9E9", () => new GpuPage());
        _pages["osd"] = new("nav.osd", "\uE7F4", () => new OsdPage());
        _pages["set"] = new("nav.settings", "\uE713", () => new SettingsPage());

        // ---- Alt gezinme çubuğu ----
        var navRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (id, page) in _pages) navRow.Children.Add(MakeNavItem(id, page));
        var bar = new Grid { Height = 56 };
        navRow.Margin = new Thickness(14, 0, 0, 0);
        bar.Children.Add(navRow);
        var bottom = new Border { Child = bar, Background = Ui.Ui.B("Panel"), BorderBrush = Ui.Ui.B("Border"), BorderThickness = new Thickness(0, 1, 0, 0) };

        var root = new DockPanel(); DockPanel.SetDock(bottom, Dock.Bottom);
        _host.Margin = new Thickness(18, 14, 18, 10);
        root.Children.Add(bottom); root.Children.Add(_host); Content = root;
        Navigate("gpu");

        Loc.Changed += () => { Title = Loc.T("app.title"); foreach (var (id, n) in _nav) n.Label.Text = Loc.T(_pages[id].Key); _cache.Clear(); Navigate(_current); };
        Closing += (_, e) => { if (App.Settings.MinimizeToTray && !_exiting) { e.Cancel = true; Hide(); } };
        Closed += (_, _) => { _shell?.Dispose(); Application.Current.Shutdown(); };
    }

    UIElement MakeNavItem(string id, Page page)
    {
        var back = new SolidColorBrush(Colors.Transparent);
        var bar = Ui.Ui.Round(new Border { Width = 26, Height = 3, Background = Ui.Ui.B("Accent"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.3, 1) }, "RadiusXs");
        var icon = Ui.Ui.Icon(page.Glyph, 15); icon.Margin = new Thickness(0, 0, 9, 0);
        var label = Ui.Ui.Text(Loc.T(page.Key), 13); label.TextWrapping = TextWrapping.NoWrap;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) }; row.Children.Add(icon); row.Children.Add(label);
        var grid = new Grid(); grid.Children.Add(row); grid.Children.Add(bar);
        var root = Ui.Ui.Round(new Border { Child = grid, Background = back, Height = 40, Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand }, "RadiusMd");
        void Tint(Color c) => back.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(140)));
        root.MouseEnter += (_, _) => { if (_current != id) Tint(Hover); };
        root.MouseLeave += (_, _) => Tint(_current == id ? Selected : Colors.Transparent);
        root.MouseLeftButtonUp += (_, _) => Navigate(id);
        _nav[id] = new NavItem { Root = root, Bar = bar, Label = label, Back = back };
        return root;
    }

    public void Navigate(string id)
    {
        _current = id;
        foreach (var (k, n) in _nav)
        {
            bool sel = k == id; var dur = TimeSpan.FromMilliseconds(200);
            n.Back.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(sel ? Selected : Colors.Transparent, dur));
            n.Bar.BeginAnimation(OpacityProperty, new DoubleAnimation(sel ? 1 : 0, dur));
            ((ScaleTransform)n.Bar.RenderTransform).BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(sel ? 1 : 0.3, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        if (!_cache.TryGetValue(id, out var page)) _cache[id] = page = _pages[id].Make();
        if (page is FrameworkElement fe) fe.HorizontalAlignment = HorizontalAlignment.Stretch;      // tüm sayfalar pencere genişliğini kullanır
        var tt = new TranslateTransform(0, 12);
        page.RenderTransform = tt; page.Opacity = 0; _host.Content = page;
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Koyu başlık çubuğu (Windows 10 1809+ / 11) ve Windows 11'de başlık rengi
        try
        {
            var h = new WindowInteropHelper(this).Handle; int on = 1; DwmSetWindowAttribute(h, 20, ref on, 4); DwmSetWindowAttribute(h, 19, ref on, 4);
            int cap = 0x0015110F; DwmSetWindowAttribute(h, 35, ref cap, 4);   // COLORREF 0x00BBGGRR = #0F1115
        }
        catch { }
        _osd = new OsdService();
        GameAttach.Start();
        _shell = new Ui.Shell(this);
        _shell.RegisterHotkeys(App.Settings.Hotkeys);
        _shell.ShowTray(Loc.T("app.title"));
        _shell.ShowRequested += RestoreFromTray;
        _shell.MenuRequested += _ => ShowTrayMenu();
        _shell.ExitRequested += Exit;
    }

    public void ReloadHotkeys() => _shell?.RegisterHotkeys(App.Settings.Hotkeys);
    void RestoreFromTray() { Show(); WindowState = WindowState.Normal; Activate(); }
    void Exit() { _exiting = true; Close(); }

    void ShowTrayMenu()
    {
        _shell!.FocusForMenu();
        var m = new ContextMenu { Style = (Style)Application.Current.FindResource("TrayMenu"), Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        MenuItem Item(string t, Action a, bool check = false, bool on = false) { var i = new MenuItem { Header = t, IsCheckable = check, IsChecked = on, Style = (Style)Application.Current.FindResource("TrayItem") }; i.Click += (_, _) => a(); return i; }
        m.Items.Add(Item(Loc.T("app.title"), RestoreFromTray));
        m.Items.Add(Item(Loc.T("osd.enable"), () => Actions.SetOsd(!App.Settings.OsdEnabled), true, App.Settings.OsdEnabled));
        m.Items.Add(Item(Loc.T("fps.enable"), () => Actions.SetLimiter(!App.Settings.LimiterEnabled), true, App.Settings.LimiterEnabled));
        m.Items.Add(new Separator { Style = (Style)Application.Current.FindResource("TraySeparator") });
        m.Items.Add(Item(Loc.Lang == "tr" ? "Çıkış" : "Exit", Exit));
        m.IsOpen = true;
    }
}
