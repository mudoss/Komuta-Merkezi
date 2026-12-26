using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GpuKontrol.Gpu;

namespace GpuKontrol.Ui;

/// <summary>Sürüklenebilir fan eğrisi: yatay sıcaklık (°C), dikey fan hızı (%). Kesik çizgi o anki GPU sıcaklığı.</summary>
internal sealed class FanCurveEditor : FrameworkElement
{
    readonly List<FanPoint> _pts; readonly GkCaps _c; readonly Action _done; int _drag = -1;
    const double L = 34, T = 10, B = 22, R = 26;

    public FanCurveEditor(List<FanPoint> points, GkCaps caps, Action done)
    {
        _pts = points; _c = caps; _done = done; MinHeight = 220; VerticalAlignment = VerticalAlignment.Stretch; Margin = new Thickness(0, 18, 0, 0); Cursor = Cursors.Hand;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; t.Tick += (_, _) => InvalidateVisual();
        Loaded += (_, _) => t.Start(); Unloaded += (_, _) => t.Stop();
    }

    double X(double temp) => L + (ActualWidth - L - R) * temp / 100;
    double Y(double speed) => T + (ActualHeight - T - B) * (1 - speed / 100);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight; if (w < 100) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string s, double x, double y) => dc.DrawText(new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, Ui.B("FgDim"), dpi), new Point(x, y));
        dc.DrawRectangle(Ui.B("PanelDeep"), null, new Rect(0, 0, w, h));
        var grid = new Pen(Ui.B("Border"), 1);
        for (int v = 0; v <= 100; v += 20)
        {
            dc.DrawLine(grid, new Point(L, Y(v)), new Point(w - R, Y(v))); Label(v + "%", 4, Y(v) - 7);
            dc.DrawLine(grid, new Point(X(v), T), new Point(X(v), h - B)); Label(v + "°C", X(v) - 11, h - B + 5);
        }
        var line = new Pen(Ui.B("Accent"), 2);
        dc.DrawLine(line, new Point(X(0), Y(_pts[0].Speed)), new Point(X(_pts[0].Temp), Y(_pts[0].Speed)));
        for (int i = 1; i < _pts.Count; i++) dc.DrawLine(line, new Point(X(_pts[i - 1].Temp), Y(_pts[i - 1].Speed)), new Point(X(_pts[i].Temp), Y(_pts[i].Speed)));
        dc.DrawLine(line, new Point(X(_pts[^1].Temp), Y(_pts[^1].Speed)), new Point(X(100), Y(_pts[^1].Speed)));
        if (App.Sensors.Find(Monitoring.SensorRole.GpuEdgeTemp)?.Value is float now)
        {
            dc.DrawLine(new Pen(Ui.B("CatGpu"), 1) { DashStyle = DashStyles.Dash }, new Point(X(now), T), new Point(X(now), h - B));
            Label($"{now:0}°C", X(now) + 4, T);
        }
        for (int i = 0; i < _pts.Count; i++) dc.DrawEllipse(Brushes.White, line, new Point(X(_pts[i].Temp), Y(_pts[i].Speed)), i == _drag ? 8 : 6, i == _drag ? 8 : 6);
        if (_drag >= 0) Label($"{_pts[_drag].Temp}°C → {_pts[_drag].Speed}%", L + 6, T);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var m = e.GetPosition(this); double best = 18;
        for (int i = 0; i < _pts.Count; i++)
        {
            double d = (new Point(X(_pts[i].Temp), Y(_pts[i].Speed)) - m).Length;
            if (d < best) { best = d; _drag = i; }
        }
        if (_drag >= 0) { CaptureMouse(); InvalidateVisual(); }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag < 0) return;
        var m = e.GetPosition(this);
        int temp = (int)Math.Round((m.X - L) / (ActualWidth - L - R) * 100), speed = (int)Math.Round((1 - (m.Y - T) / (ActualHeight - T - B)) * 100);
        // komşu noktaların arasında kalır: sıcaklık ve hız azalamaz
        int loT = _drag > 0 ? _pts[_drag - 1].Temp : _c.FanTempLo, hiT = _drag < _pts.Count - 1 ? _pts[_drag + 1].Temp : _c.FanTempHi;
        int loS = _drag > 0 ? _pts[_drag - 1].Speed : _c.FanSpeedLo, hiS = _drag < _pts.Count - 1 ? _pts[_drag + 1].Speed : _c.FanSpeedHi;
        _pts[_drag] = new FanPoint(Math.Clamp(temp, loT, Math.Max(loT, hiT)), Math.Clamp(speed, loS, Math.Max(loS, hiS)));
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag < 0) return;
        _drag = -1; ReleaseMouseCapture(); InvalidateVisual(); _done();
    }
}
