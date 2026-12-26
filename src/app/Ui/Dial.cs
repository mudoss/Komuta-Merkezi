using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace GpuKontrol.Ui;

/// <summary>Ibreli kadran (saat göstergesi): ışıklı çentikler, ilerleme yayı ve animasyonlu ibre. Kategori renginde.</summary>
internal sealed class DialGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(DialGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get; set; } = 3000;
    readonly string _key; bool _has;
    public DialGauge(string colorKey) { _key = colorKey; Width = 150; Height = 150; }

    public void Show(double? v, double? max = null)
    {
        if (max is double m && m > 0) Maximum = m;
        if (v is not double x) { _has = false; BeginAnimation(ValueProperty, null); Value = 0; InvalidateVisual(); return; }
        _has = true;
        BeginAnimation(ValueProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(450)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    static Point P(Point c, double r, double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(ActualWidth / 2, ActualHeight / 2); double r = Math.Min(ActualWidth, ActualHeight) / 2 - 8;
        double frac = _has ? Math.Clamp(Value / Math.Max(1e-6, Maximum), 0, 1) : 0;
        var color = ((SolidColorBrush)Ui.B(_key)).Color; var brush = Ui.B(_key);
        bool round = Application.Current.Resources["RoundCaps"] is true; var cap = round ? PenLineCap.Round : PenLineCap.Flat;
        dc.DrawEllipse(Ui.B("PanelDeep"), new Pen(Ui.B("Border2"), 1), c, r + 6, r + 6);

        // ilerleme yayı
        PathGeometry Arc(double sweep) { var f = new PathFigure { StartPoint = P(c, r - 2, 135) }; f.Segments.Add(new ArcSegment(P(c, r - 2, 135 + sweep), new Size(r - 2, r - 2), 0, sweep > 180, SweepDirection.Clockwise, true)); return new PathGeometry(new[] { f }); }
        dc.DrawGeometry(null, new Pen(Ui.B("PanelHi"), 9) { StartLineCap = cap, EndLineCap = cap }, Arc(270));
        if (frac > 0.004) dc.DrawGeometry(null, new Pen(brush, 9) { StartLineCap = cap, EndLineCap = cap }, Arc(270 * frac));

        // çentikler (yanan kısım kategori renginde)
        const int ticks = 27;
        for (int i = 0; i <= ticks; i++)
        {
            double a = 135 + 270.0 * i / ticks; bool lit = (double)i / ticks <= frac && _has;
            dc.DrawLine(new Pen(lit ? new SolidColorBrush(Color.FromArgb(230, color.R, color.G, color.B)) : new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), i % 3 == 0 ? 2 : 1), P(c, r - 14, a), P(c, r - (i % 3 == 0 ? 22 : 19), a));
        }

        // ibre
        double na = 135 + 270 * frac;
        dc.DrawLine(new Pen(Brushes.White, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, P(c, 4, na + 180), P(c, r - 26, na));
        dc.DrawEllipse(Ui.B("PanelHi"), new Pen(brush, 2), c, 8, 8);
    }
}
