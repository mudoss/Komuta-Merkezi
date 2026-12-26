using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GpuKontrol.Ui;

internal static class Ui
{
    public const double Gap = 14, Pad = 14;      // tüm sayfalarda aynı kart aralığı ve iç boşluk
    public static Brush B(string key) => (Brush)Application.Current.Resources[key];
    public static TextBlock Text(string s, double size = 13, bool dim = false, bool bold = false) =>
        new() { Text = s, FontSize = size, Foreground = B(dim ? "FgDim" : "Fg"), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    public static Button Btn(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 5, 14, 5), MinHeight = 32, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        b.Click += (_, _) => click(); return b;
    }
    public static CheckBox Check(string text, bool value, Action<bool> on)
    {
        var c = new CheckBox { Content = text, IsChecked = value, Foreground = B("Fg"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 2) };
        c.Click += (_, _) => on(c.IsChecked == true); return c;
    }
    public static Slider Slide(double min, double max, double value, Action<double> on, double width = 180)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = width, VerticalAlignment = VerticalAlignment.Center };
        s.ValueChanged += (_, e) => on(e.NewValue); return s;
    }
    public static ComboBox Combo<T>(IEnumerable<T> items, T selected, Action<T> on, double width = 180)
    {
        var c = new ComboBox { Width = width, ItemsSource = items.ToList(), SelectedItem = selected, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is T t) on(t); }; return c;
    }
    public static TextBox Input(string value, Action<string> on, double width = 110)
    {
        var t = new TextBox { Text = value, Width = width, MinHeight = 32, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        t.LostFocus += (_, _) => on(t.Text); t.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) on(t.Text); }; return t;
    }
    /// <summary>Yatay satır: öğeler dikeyde ortalanır; aralarında 10 px boşluk kalır, son öğenin sağ kenarı hizayı bozmaz.</summary>
    public static StackPanel Row(params UIElement[] c)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        for (int i = 0; i < c.Length; i++)
        {
            if (c[i] is FrameworkElement f)
            {
                f.Margin = new Thickness(f.Margin.Left, f.Margin.Top, i == c.Length - 1 ? 0 : 10, f.Margin.Bottom);
                if (f.VerticalAlignment == VerticalAlignment.Stretch) f.VerticalAlignment = VerticalAlignment.Center;
            }
            p.Children.Add(c[i]);
        }
        return p;
    }
    public static StackPanel Col(params UIElement[] c) { var p = new StackPanel(); foreach (var x in c) p.Children.Add(x); return p; }
    public static T Round<T>(T b, string key = "RadiusMd") where T : Border { b.SetResourceReference(Border.CornerRadiusProperty, key); return b; }
    public static Border Card(UIElement child, double pad = Pad) =>
        Round(new Border { Child = child, Background = B("Panel"), BorderBrush = B("Border"), BorderThickness = new Thickness(1), Padding = new Thickness(pad), Margin = new Thickness(0, 0, 0, Gap) }, "RadiusLg");
    /// <summary>İki eşit sütun: iki kart aynı hizada başlar, aynı hizada biter; aralarında 14 px boşluk kalır.</summary>
    public static Grid Pair(UIElement left, UIElement right, double leftWeight = 1, double rightWeight = 1)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, Gap) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftWeight, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightWeight, GridUnitType.Star) });
        foreach (var x in new[] { left, right })
            if (x is FrameworkElement f) { f.Margin = new Thickness(0); f.VerticalAlignment = VerticalAlignment.Stretch; }
        Grid.SetColumn(right, 2);
        g.Children.Add(left); g.Children.Add(right);
        return g;
    }
    /// <summary>Eşit yükseklikli sütunlar: öğeler üstten başlar, sütunlar aynı hizada biter.</summary>
    public static Grid Columns(StackPanel left, StackPanel right, double leftWeight = 1, double rightWeight = 1)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, Gap) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftWeight, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightWeight, GridUnitType.Star) });
        left.VerticalAlignment = right.VerticalAlignment = VerticalAlignment.Stretch;
        Grid.SetColumn(right, 2);
        g.Children.Add(left); g.Children.Add(right);
        return g;
    }
    /// <summary>Gradyanlı, belirgin çerçeveli ana panel (Afterburner tarzı).</summary>
    public static Border Frame(UIElement child, double pad = Pad) =>
        Round(new Border { Child = child, Background = (Brush)Application.Current.Resources["PanelGrad"], BorderBrush = B("Border2"), BorderThickness = new Thickness(1), Padding = new Thickness(pad) }, "RadiusLg");
    /// <summary>Panel başlığı: BÜYÜK HARF, altında ince çizgi.</summary>
    public static StackPanel Heading(string text)
    {
        var t = Text(text.ToUpper(System.Globalization.CultureInfo.GetCultureInfo(Core.Loc.Lang == "tr" ? "tr-TR" : "en-US")), 12.5, false, true);
        var line = new Border { Height = 1, Background = B("Border"), Margin = new Thickness(0, 8, 0, 8) };
        return Col(t, line);
    }
    /// <summary>Kart başlığı: simge + başlık; tüm sayfalarda aynı yükseklik ve hiza.</summary>
    public static StackPanel Head(string title, string? glyph)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        if (glyph != null) { var i = Icon(glyph, 16, "Accent"); i.Margin = new Thickness(0, 0, 10, 0); head.Children.Add(i); }
        head.Children.Add(Text(title, 14, false, true));
        return head;
    }
    /// <summary>Başlıklı kart (tam genişlikte, sayfa sonunda kullanılır).</summary>
    public static Border Section(string title, string? glyph, params UIElement[] content)
    {
        var col = new StackPanel();
        col.Children.Add(Head(title, glyph));
        foreach (var c in content) col.Children.Add(c);
        return Card(col);
    }
    /// <summary>Kart içindeki ayar grubu (kartın içinde alt bölüm başlığı).</summary>
    public static StackPanel Group(string title, string? glyph, params UIElement[] content)
    {
        var col = new StackPanel();
        col.Children.Add(Head(title, glyph));
        foreach (var c in content) col.Children.Add(c);
        return col;
    }
    /// <summary>Grupları dikeyde aynı boşlukla dizer: ilk grup boşluksuz başlar, son grup boşluksuz biter.</summary>
    public static StackPanel Groups(params UIElement[] items)
    {
        var p = new StackPanel();
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] is FrameworkElement f && i > 0) f.Margin = new Thickness(0, 16, 0, 0);
            p.Children.Add(items[i]);
        }
        return p;
    }
    /// <summary>Sayfa sütunu: tam yükseklikte kart. Başlık, iç boşluk ve hizalar tüm sütunlarda aynıdır; içerik gerekirse kendi içinde kaydırılır.</summary>
    public static Border PageCard(string title, string? glyph, UIElement body)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(Head(title, glyph));
        var sc = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var host = new ScrollHint(sc, "Panel"); Grid.SetRow(host, 1); grid.Children.Add(host);
        return Round(new Border { Child = grid, Background = B("Panel"), BorderBrush = B("Border"), BorderThickness = new Thickness(1), Padding = new Thickness(Pad) }, "RadiusLg");
    }
    /// <summary>Küçük simge düğmesi (örn. yukarı/aşağı).</summary>
    public static Button IconBtn(string glyph, Action click, string? tip = null)
    {
        var b = new Button { Content = Icon(glyph, 12), Width = 30, Height = 28, Padding = new Thickness(0), Margin = new Thickness(4, 0, 0, 0), ToolTip = tip };
        b.Click += (_, _) => click(); return b;
    }
    /// <summary>Kategori başlığı: renkli çubuk + başlık (GPU kırmızı, CPU mavi...).</summary>
    public static StackPanel CategoryHeader(string title, string colorKey)
    {
        var bar = Round(new Border { Width = 4, Height = 18, Background = B(colorKey), Margin = new Thickness(0, 0, 10, 0) }, "RadiusXs");
        var t = Text(title, 16, false, true);
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 6, 0, 12) }; p.Children.Add(bar); p.Children.Add(t); return p;
    }
    /// <summary>Eşit genişlikte n sütunlu satır; öğeler birden çok sütun kaplayabilir.</summary>
    public static Grid EqualRow(int cols, params (UIElement El, int Span)[] items)
    {
        var g = new Grid();
        for (int i = 0; i < cols; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
        int c = 0;
        foreach (var (el, span) in items) { Grid.SetColumn(el, c); Grid.SetColumnSpan(el, span); g.Children.Add(el); c += span; }
        return g;
    }
    public const string IconFont = "Segoe MDL2 Assets";
    public static TextBlock Icon(string glyph, double size = 18, string brush = "Fg") =>
        new() { Text = glyph, FontFamily = new FontFamily(IconFont), FontSize = size, Foreground = B(brush), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    /// <summary>Sayfa başlığı: tüm sayfalarda aynı yükseklikte; içerik hep aynı hizadan başlar.</summary>
    public static StackPanel PageHeader(string title, string subtitle) =>
        Col(Text(title, 22, false, true), new TextBlock { Text = subtitle, FontSize = 12, Foreground = B("FgDim"), Margin = new Thickness(0, 2, 0, 12), TextWrapping = TextWrapping.Wrap });
    /// <summary>Soldan başlık + açıklama, sağda denetim. Denetimin sağ kenarı her satırda aynı çizgide biter.</summary>
    public static Grid SettingRow(string title, string? desc, UIElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = 32 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 100 });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Text(title, 14));
        if (!string.IsNullOrEmpty(desc)) { var d = Text(desc, 12, true); d.Margin = new Thickness(0, 2, 16, 0); left.Children.Add(d); }
        if (control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            fe.Margin = new Thickness(fe.Margin.Left == 0 ? 10 : fe.Margin.Left, fe.Margin.Top, 0, fe.Margin.Bottom);
        }
        var holder = new Border { Child = control, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetColumn(holder, 1);
        g.Children.Add(left); g.Children.Add(holder); return g;
    }
    public static Border Divider() => new() { Height = 1, Background = B("Border"), Margin = new Thickness(0, 8, 0, 8) };
    public static TextBlock Label(string s, double w = 130) { var t = Text(s, 13, true); t.Width = w; return t; }
}

/// <summary>Kaydırılabilir alan: kaydırma çubuğu görünmez. İçerik alana sığmıyorsa üst/alt kenarda ok belirir; oka tıklayınca kaydırılır.</summary>
internal sealed class ScrollHint : Grid
{
    readonly ScrollViewer _sc; readonly Grid _top, _bottom;
    public ScrollHint(ScrollViewer sc, string backgroundKey = "Panel")
    {
        _sc = sc; ClipToBounds = true;
        Children.Add(sc);
        _top = Make(true, backgroundKey); _bottom = Make(false, backgroundKey);
        Children.Add(_top); Children.Add(_bottom);
        sc.ScrollChanged += (_, _) => Update(); sc.SizeChanged += (_, _) => Update(); Loaded += (_, _) => Update();
        Update();
    }
    Grid Make(bool top, string key)
    {
        var g = new Grid { Height = 34, VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        g.Children.Add(new Border
        {
            Background = Ui.B(key), IsHitTestVisible = false,
            OpacityMask = new LinearGradientBrush(Color.FromArgb((byte)(top ? 255 : 0), 0, 0, 0), Color.FromArgb((byte)(top ? 0 : 255), 0, 0, 0), 90)
        });
        bool tr = Core.Loc.Lang == "tr";
        var arrow = new Border
        {
            Child = Ui.Icon(top ? "\uE70E" : "\uE70D", 10, "Accent"), Width = 34, Height = 18, CornerRadius = new CornerRadius(9), Background = Ui.B("PanelHi"),
            BorderBrush = Ui.B("Border"), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom, Margin = new Thickness(0, top ? 3 : 0, 0, top ? 0 : 3),
            Cursor = System.Windows.Input.Cursors.Hand, ToolTip = top ? (tr ? "Yukarı kaydır" : "Scroll up") : (tr ? "Aşağı kaydır" : "Scroll down")
        };
        arrow.MouseLeftButtonUp += (_, _) => Scroll(top ? -1 : 1);
        g.Children.Add(arrow);
        return g;
    }
    void Update()
    {
        _top.Visibility = _sc.VerticalOffset > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        _bottom.Visibility = _sc.ScrollableHeight > 0.5 && _sc.VerticalOffset < _sc.ScrollableHeight - 0.5 ? Visibility.Visible : Visibility.Collapsed;
    }
    void Scroll(int dir)
    {
        double step = Math.Max(60, _sc.ViewportHeight - 40);
        _sc.ScrollToVerticalOffset(Math.Clamp(_sc.VerticalOffset + dir * step, 0, _sc.ScrollableHeight));
        Update();
    }
}

/// <summary>Sensör geçmişi / kare süresi grafiği. Kaynak, eskiden yeniye değer listesi döndürür.</summary>
internal sealed class GraphView : FrameworkElement
{
    public Func<IReadOnlyList<float>>? Source { get; set; }
    public string Unit { get; set; } = "";
    public string ColorKey { get; set; } = "Accent";
    public bool ShowRange { get; set; } = true;
    public GraphView() { Height = 90; MinWidth = 160; ClipToBounds = true; }
    public void Refresh() => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        double rad = ((CornerRadius)Application.Current.Resources["RadiusSm"]).TopLeft;
        dc.DrawRoundedRectangle(Ui.B("PanelHi"), null, new Rect(0, 0, ActualWidth, ActualHeight), rad, rad);
        var data = Source?.Invoke();
        if (data == null || data.Count < 2) return;
        float min = data.Min(), max = data.Max(); if (max - min < 1e-3f) max = min + 1;
        double top = ShowRange ? 18 : 4, w = ActualWidth - 8, h = ActualHeight - top - 4;
        var fig = new PathFigure { IsClosed = false };
        for (int i = 0; i < data.Count; i++)
        {
            var p = new Point(4 + w * i / (data.Count - 1), top + h * (1 - (data[i] - min) / (max - min)));
            if (i == 0) fig.StartPoint = p; else fig.Segments.Add(new LineSegment(p, true));
        }
        dc.DrawGeometry(null, new Pen(Ui.B(ColorKey), 1.6) { LineJoin = PenLineJoin.Round }, new PathGeometry(new[] { fig }));
        if (!ShowRange) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText($"{min:0.#} – {max:0.#} {Unit}", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Ui.B("FgDim"), dpi);
        dc.DrawText(ft, new Point(6, 2));
    }
}
