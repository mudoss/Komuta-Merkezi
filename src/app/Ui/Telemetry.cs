using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using GpuKontrol.Core;
using GpuKontrol.Monitoring;
using GpuKontrol.Osd;
using Microsoft.Win32;

namespace GpuKontrol;

internal static class StatScale
{
    /// <summary>Ölçek üst sınırı: sabit sınırı olanlar sabit, diğerleri gözlenen en yüksek değere göre; VRAM/RAM toplam bellek.</summary>
    public static double MaxFor(OsdStat st, MonitorStats.Series s)
    {
        double Dyn(double floor, double mul) => s.HasData ? Math.Max(floor, Math.Ceiling(s.Max * mul / 10) * 10) : floor;
        double? Sensor(SensorRole r) => App.Sensors.Find(r)?.Value is float f ? f : null;
        return st switch
        {
            OsdStat.GpuTemp or OsdStat.GpuMemTemp => 110, OsdStat.GpuJunction => 120, OsdStat.CpuTemp => 100,
            OsdStat.FanPercent or OsdStat.GpuUsage or OsdStat.MemController or OsdStat.CpuUsage => 100, OsdStat.GpuVoltage => 1.5,
            OsdStat.GpuClock => Dyn(3000, 1.15), OsdStat.GpuMemClock => Dyn(2200, 1.1), OsdStat.CpuFreq => Dyn(5000, 1.15),
            OsdStat.GpuPower => Dyn(120, 1.2), OsdStat.CpuPower => Dyn(100, 1.2), OsdStat.Fan => Dyn(2500, 1.25),
            OsdStat.Fps or OsdStat.AvgFps or OsdStat.Low1 or OsdStat.Low01 => Dyn(60, 1.2), OsdStat.Frametime => Dyn(33, 1.2),
            OsdStat.Vram => Sensor(SensorRole.VramTotal) is double t ? t / 1024 : 12,
            OsdStat.Ram => Sensor(SensorRole.RamUsed) is double u && Sensor(SensorRole.RamAvailable) is double a ? u + a : 32,
            _ => 100
        };
    }
}

/// <summary>Telemetri kartı: ad, büyük değer, MIN/ORT/MAKS ve sağda geçmiş çizgisi (VRAM/RAM için parçalı doluluk çubuğu).</summary>
internal sealed class TeleCard : FrameworkElement
{
    readonly OsdStat _stat; readonly string _key; readonly float[] _frames = new float[120];
    public TeleCard(OsdStat stat) { _stat = stat; _key = OsdLayout.BrushKey(OsdLayout.CategoryOf(stat)); MinHeight = 44; ClipToBounds = true; Margin = new Thickness(0, 0, 8, 6); MinHeight = 0; Cursor = System.Windows.Input.Cursors.Hand; }
    static readonly HashSet<OsdStat> Expanded = new();      // MIN/ORT/MAKS açık olan kartlar

    protected override void OnMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!Expanded.Remove(_stat)) Expanded.Add(_stat);
        InvalidateVisual();
    }
    public void Refresh() => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 120 || h < 18) return;
        double rad = ((CornerRadius)Application.Current.Resources["RadiusSm"]).TopLeft, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRoundedRectangle(Ui.Ui.B("PanelDeep"), new Pen(Ui.Ui.B("Border"), 1), new Rect(0.5, 0.5, w - 1, h - 1), rad, rad);
        var color = ((SolidColorBrush)Ui.Ui.B(_key)).Color; var brush = Ui.Ui.B(_key);
        dc.DrawRectangle(brush, null, new Rect(0, 6, 3, h - 12));
        FormattedText T(string s, double size, Brush b, bool bold = false) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, b, dpi);

        var s = App.Stats.Get(_stat); string unit = MonitorStats.UnitOf(_stat); bool tall = h >= 50;
        bool tr = Loc.Lang == "tr";
        string name = (_stat switch { OsdStat.Vram => tr ? "VRAM Kullanım" : "VRAM Usage", OsdStat.Ram => tr ? "RAM Kullanım" : "RAM Usage", OsdStat.CpuFreq => tr ? "CPU Saat" : "CPU Clock", _ => OsdLabels.Of(_stat, Loc.Lang) }).ToUpper(CultureInfo.GetCultureInfo(Loc.Lang == "tr" ? "tr-TR" : "en-US"));
        bool open = Expanded.Contains(_stat) && s.HasData;
        string stats = open ? $"MIN {MonitorStats.Format(_stat, s.Min)}  ·  {(tr ? "ORT" : "AVG")} {MonitorStats.Format(_stat, s.Average)}  ·  {(tr ? "MAKS" : "MAX")} {MonitorStats.Format(_stat, s.Max)}" : "";
        if (h < 46)     // küçük pencere: tek satır (ad solda, değer sağda); tıklanınca adın yerine MIN/ORT/MAKS
        {
            var left = T(open ? stats : name, 10, Ui.Ui.B("FgDim"), !open);
            var right = T(s.Value is double cv ? $"{MonitorStats.Format(_stat, cv)} {unit}" : "—", Math.Clamp(h * 0.5, 11, 16), Ui.Ui.B("Fg"), true);
            left.MaxTextWidth = Math.Max(10, w - right.Width - 30); left.MaxLineCount = 1; left.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(left, new Point(12, (h - left.Height) / 2));
            dc.DrawText(right, new Point(w - right.Width - 10, (h - right.Height) / 2));
            return;
        }
        bool foot = open && h >= 58;      // yer varsa alta, yoksa adın yanına
        dc.DrawText(T(open && !foot ? stats : name, 10, Ui.Ui.B("FgDim"), !open || foot), new Point(12, 2));
        var val = T(s.Value is double v ? MonitorStats.Format(_stat, v) : "—", tall ? 20 : 17, Ui.Ui.B("Fg"), true);
        dc.DrawText(val, new Point(12, tall ? 16 : 15));
        var unitFt = T(unit, 11, Ui.Ui.B("FgDim")); double uy = (tall ? 16 : 15) + (tall ? 8 : 5);
        dc.DrawText(unitFt, new Point(12 + val.Width + 4, uy));
        if (foot) dc.DrawText(T(stats, 9, Ui.Ui.B("FgDim")), new Point(12, h - 14));
        double x0 = Math.Max(150, w * 0.52), x1 = w - 12, y0 = open && !foot ? 18 : 8, y1 = h - 8;
        if (x1 - x0 < 40) return;
        if (_stat is OsdStat.Vram or OsdStat.Ram)
        {
            double frac = s.Value is double u ? Math.Clamp(u / StatScale.MaxFor(_stat, s), 0, 1) : 0; int n = (int)((x1 - x0) / 5);
            for (int i = 0; i < n; i++)
            {
                bool lit = (double)(i + 1) / n <= frac + 1e-9; double x = x0 + i * 5;
                dc.DrawRectangle(lit ? brush : new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), null, new Rect(x, y0 + (y1 - y0) * 0.35, 3, (y1 - y0) * 0.65));
            }
            return;
        }
        float[] data; if (_stat == OsdStat.Frametime) { int n = App.Link.CopyRecent(_frames); data = _frames.Take(n).ToArray(); } else data = s.Last(120);
        if (data.Length < 2) return;
        float mn = data.Min(), mx = data.Max(); if (mx - mn < 1e-3f) { mn -= 1; mx += 1; }
        var pts = new List<Point>(); for (int i = 0; i < data.Length; i++) pts.Add(new Point(x0 + (x1 - x0) * i / (data.Length - 1), y1 - (y1 - y0) * (data[i] - mn) / (mx - mn)));
        var line = new PathFigure { StartPoint = pts[0] }; foreach (var p in pts.Skip(1)) line.Segments.Add(new LineSegment(p, true));
        var area = new PathFigure { StartPoint = new Point(pts[0].X, y1), IsClosed = true }; foreach (var p in pts) area.Segments.Add(new LineSegment(p, false)); area.Segments.Add(new LineSegment(new Point(pts[^1].X, y1), false));
        var fill = new LinearGradientBrush(Color.FromArgb(90, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
        dc.DrawGeometry(fill, null, new PathGeometry(new[] { area }));
        dc.DrawGeometry(null, new Pen(brush, 1.6) { LineJoin = PenLineJoin.Round }, new PathGeometry(new[] { line }));
    }
}

/// <summary>Donanım telemetrisi paneli: OSD'de seçili istatistikler, pencereye sığacak ızgarada (kaydırma gerekmez).</summary>
internal sealed class TelemetryPanel : UserControl
{
    readonly Grid _body = new(); readonly List<TeleCard> _cards = new();
    static bool Tr => Loc.Lang == "tr";

    public TelemetryPanel()
    {
        var intervals = new[] { 250, 500, 1000, 2000, 5000 };
        var interval = Ui.Ui.Combo(intervals, intervals.Contains(App.Settings.SensorIntervalMs) ? App.Settings.SensorIntervalMs : 1000,
            v => { App.Sensors.IntervalMs = v; App.Settings.SensorIntervalMs = v; App.Settings.Save(); App.Stats.Restart(); }, 84);
        var tools = Ui.Ui.Row(Ui.Ui.Text("ms", 11, true), interval, Ui.Ui.Btn("CSV", ExportCsv), Ui.Ui.Btn(Tr ? "Sıfırla" : "Reset", () => App.Stats.ResetStats()));
        tools.HorizontalAlignment = HorizontalAlignment.Right; tools.Margin = new Thickness(0);
        var head = new Grid(); head.Children.Add(Ui.Ui.Heading(Tr ? "Donanım telemetrisi" : "Hardware telemetry")); head.Children.Add(tools);
        var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head);
        var scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        scroll.SizeChanged += (_, _) => Fit(scroll); _body.LayoutUpdated += (_, _) => Fit(scroll);
        dock.Children.Add(new Ui.ScrollHint(scroll, "PanelGrad"));
        Content = Ui.Ui.Frame(dock, 14); Build();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) => { if (!IsVisible) return; Discover(); if (Seen.Count != _built) Build(); foreach (var c in _cards) c.Refresh(); if (_driverBtn != null && !DriverSetup.CpuSensorsMissing()) _driverBtn.Visibility = Visibility.Collapsed; };
        Loaded += (_, _) => t.Start(); Unloaded += (_, _) => t.Stop();      // sayfa ekranda değilken çalışmaz
        IsVisibleChanged += (_, e) => { if ((bool)e.NewValue) Build(); };      // OSD seçimi değiştiyse yenile
    }

    // Sabit düzen: her satır yan yana iki değer
    static readonly (OsdCategory Cat, string Title, OsdStat[][] Rows)[] Groups =
    {
        (OsdCategory.Gpu, "GPU", new[] {
            new[] { OsdStat.GpuTemp, OsdStat.GpuJunction }, new[] { OsdStat.GpuClock, OsdStat.GpuMemClock },
            new[] { OsdStat.GpuPower, OsdStat.GpuVoltage }, new[] { OsdStat.Fan, OsdStat.FanPercent },
            new[] { OsdStat.VramTotal, OsdStat.Vram } }),
        (OsdCategory.Cpu, "CPU / RAM", new[] {
            new[] { OsdStat.CpuTemp, OsdStat.CpuPower }, new[] { OsdStat.CpuFreq, OsdStat.CpuUsage },
            new[] { OsdStat.RamClock, OsdStat.Ram } }),
    };
    static readonly HashSet<OsdStat> Seen = new();      // bir kez okunan değer desteklenir sayılır
    int _built = -1;

    static bool Discover()
    {
        foreach (var s in Groups.SelectMany(g => g.Rows).SelectMany(r => r)) if (App.Stats.Get(s).Value != null) Seen.Add(s);
        return Seen.Count > 0;
    }

    Button? _driverBtn;

    void Fit(ScrollViewer scroll)
    {
        int headers = _body.Children.OfType<Grid>().Count();
        double min = (_body.RowDefinitions.Count - headers) * 32 + headers * 30, h = Math.Max(min, scroll.ActualHeight);
        if (double.IsNaN(_body.Height) || Math.Abs(_body.Height - h) > 0.5) _body.Height = h;
    }

    void Build()
    {
        _body.Children.Clear(); _body.RowDefinitions.Clear(); _body.ColumnDefinitions.Clear(); _cards.Clear(); _driverBtn = null;
        Discover(); _built = Seen.Count;
        _body.ColumnDefinitions.Add(new ColumnDefinition()); _body.ColumnDefinitions.Add(new ColumnDefinition());
        int row = 0;
        foreach (var (cat, title, rows) in Groups)
        {
            var visible = rows.Select(r => r.Where(Seen.Contains).ToArray()).Where(r => r.Length > 0).ToList();
            bool needDriver = cat == OsdCategory.Cpu && DriverSetup.CpuSensorsMissing();
            if (visible.Count == 0 && !needDriver) continue;
            string key = OsdLayout.BrushKey(cat);
            _body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var head = new Grid { Margin = new Thickness(0, row == 0 ? 0 : 6, 8, 4) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = Ui.Ui.Text(title, 12, false, true); label.Foreground = Ui.Ui.B(key); label.Margin = new Thickness(2, 0, 10, 0);
            var line = new Border { Height = 1, Background = Ui.Ui.B(key), Opacity = 0.45, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(line, 1); head.Children.Add(label); head.Children.Add(line);
            if (needDriver)
            {
                _driverBtn = Ui.Ui.Btn(Tr ? "CPU sensör sürücüsünü kur" : "Install CPU sensor driver", InstallDriver);
                _driverBtn.Padding = new Thickness(10, 2, 10, 2); _driverBtn.MinHeight = 24; _driverBtn.FontSize = 11; _driverBtn.Margin = new Thickness(10, 0, 0, 0);
                _driverBtn.ToolTip = Tr ? "CPU sıcaklığı, gücü ve çekirdek saatleri için PawnIO sürücüsü gerekir" : "CPU temperature, power and core clocks need the PawnIO driver";
                Grid.SetColumn(_driverBtn, 2); head.Children.Add(_driverBtn);
            }
            // ilk açılışta bir kez sorulur; sonrasında düğme durur
            if (needDriver && !App.Settings.DriverAsked && App.Sensors.Sensors.Count > 0 && !DriverSetup.IsInstalled())
            {
                App.Settings.DriverAsked = true; App.Settings.Save();
                Dispatcher.BeginInvoke(new Action(InstallDriver));
            }
            Grid.SetRow(head, row++); Grid.SetColumnSpan(head, 2); _body.Children.Add(head);
            foreach (var pair in visible)
            {
                _body.RowDefinitions.Add(new RowDefinition());
                for (int i = 0; i < pair.Length; i++)
                {
                    var card = new TeleCard(pair[i]); Grid.SetRow(card, row); Grid.SetColumn(card, i);
                    if (pair.Length == 1) Grid.SetColumnSpan(card, 2);
                    _body.Children.Add(card); _cards.Add(card);
                }
                row++;
            }
        }
    }

    void InstallDriver()
    {
        if (Ui.Dialog.Show(Tr ? "CPU sıcaklığı, gücü ve çekirdek saatleri için programla gelen PawnIO sürücüsü kurulacak (imzalı çekirdek sürücüsü). Devam edilsin mi?"
                               : "The bundled PawnIO driver (a signed kernel driver) will be installed for CPU temperature, power and core clocks. Continue?",
            Loc.T("app.title"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (_driverBtn != null) _driverBtn.IsEnabled = false;
        Task.Run(DriverSetup.InstallPawnIo).ContinueWith(t => Dispatcher.Invoke(() =>
        {
            Ui.Dialog.Show(t.Result.Message, Loc.T("app.title"), MessageBoxButton.OK, t.Result.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            if (_driverBtn != null) _driverBtn.IsEnabled = true;
        }));
    }

    void ExportCsv()
    {
        var d = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"telemetry-{DateTime.Now:yyyyMMdd-HHmmss}.csv" };
        if (d.ShowDialog() != true) return;
        try { App.Stats.ExportCsv(d.FileName, Seen.OrderBy(x => x), Loc.Lang); } catch (Exception e) { App.Log.Error("CSV", e); Ui.Dialog.Show(e.Message); }
    }
}
