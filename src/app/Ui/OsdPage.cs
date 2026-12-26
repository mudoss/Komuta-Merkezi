using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GpuKontrol.Core;
using GpuKontrol.Osd;
using GpuKontrol.Settings;
using Microsoft.Win32;

namespace GpuKontrol;

/// <summary>
/// OSD editörü ve canlı önizleme. Önizleme, oyun içi OSD ile AYNI OsdRenderer'ı kullanır; her değişiklik hemen yeniden çizilir.
/// Önizleme, 1920x1080 bir ekranın küçültülmüş halidir; OSD'yi sürükleyerek konumlandırabilirsin.
/// </summary>
public sealed class OsdPage : UserControl
{
    const double Shrink = 2.8, W = 1920 / Shrink, H = 1080 / Shrink;
    readonly Canvas _screen = new() { Width = W, Height = H, Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x3A, 0x4A), Color.FromRgb(0x14, 0x1B, 0x24), 60), ClipToBounds = true };
    readonly Image _img = new() { Stretch = Stretch.Fill, Cursor = Cursors.SizeAll };
    readonly StackPanel _items = new(), _midBody = new(), _rightBody = new();
    readonly TextBlock _note = Ui.Ui.Text("", 12, true);
    readonly IOsdValues _sample = new SampleOsdValues(), _live = new LiveOsdValues(App.Sensors, App.Link);
    bool _useSample, _building;
    readonly Ui.PreviewScene _scene = new(W, H);
    IOsdValues? _preview;
    OsdFrame? _frame;
    OsdLayout L => App.Settings.ActiveLayout;
    static bool Tr => Loc.Lang == "tr";

    public OsdPage()
    {
        _preview = new Ui.PreviewValues(_live, _scene);
        _screen.Children.Add(_scene); _screen.Children.Add(_img);
        _img.MouseLeftButtonDown += (_, e) => { _grab = e.GetPosition(_img); _img.CaptureMouse(); };
        _img.MouseMove += Drag;
        _img.MouseLeftButtonUp += (_, _) => { _img.ReleaseMouseCapture(); Rebuild(); };

        // Üç eşit sütun: istatistikler | önizleme, düzen, konum | görünüm, kategori renkleri.
        // Üç kart da aynı hizada başlar, aynı hizada biter ve aynı genişliktedir.
        var grid = new Grid();
        for (int i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < 2) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Ui.Ui.Gap) });
        }
        var stats = Ui.Ui.PageCard(Tr ? "İstatistikler" : "Statistics", "\uE9D9", _items);
        var mid = Ui.Ui.PageCard(Tr ? "Önizleme" : "Preview", "\uE7F4", _midBody);
        var right = Ui.Ui.PageCard(Tr ? "Görünüm" : "Appearance", "\uE790", _rightBody);
        Grid.SetColumn(mid, 2); Grid.SetColumn(right, 4);
        grid.Children.Add(stats); grid.Children.Add(mid); grid.Children.Add(right);

        var page = new DockPanel();
        var header = Ui.Ui.PageHeader(Loc.T("nav.osd"), Tr ? "Oyun içi göstergeyi düzenle; değişiklikler anında önizlemede görünür" : "Edit the in-game overlay; changes appear instantly in the preview");
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header); page.Children.Add(grid); Content = page;
        Rebuild();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) => { if (IsVisible && !_useSample) Redraw(); };
        Loaded += (_, _) => t.Start(); Unloaded += (_, _) => t.Stop();      // sayfa ekranda değilken çalışmaz
    }

    void Changed() { if (_building) return; App.Settings.Save(); Actions.Notify(); Redraw(); }

    void Rebuild()
    {
        _building = true; _items.Children.Clear(); _midBody.Children.Clear(); _rightBody.Children.Clear();
        // Kalıcı öğeler eski kapsayıcıdan ayrılmalı; yoksa yeniden çizim yarıda kalır ve ayarlar kaybolur
        if (_screen.Parent is Viewbox oldView) oldView.Child = null;
        (_note.Parent as Panel)?.Children.Remove(_note);

        // ---- Sol sütun: istatistik listesi (kompakt) ----
        for (int i = 0; i < L.Items.Count; i++)
        {
            int idx = i; var it = L.Items[i];
            var dot = Ui.Ui.Round(new Border { Width = 4, Height = 18, Background = Ui.Ui.B(OsdLayout.BrushKey(OsdLayout.CategoryOf(it.Stat))), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }, "RadiusXs");
            var sw = Ui.Ui.Check(it.CustomLabel ?? OsdLabels.Of(it.Stat, Loc.Lang), it.Visible, v => { it.Visible = v; Changed(); });
            sw.Margin = new Thickness(0);
            var row = new Grid { Height = 32 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var up = Ui.Ui.IconBtn("\uE70E", () => Move(idx, -1), Tr ? "Yukarı" : "Up"); var dn = Ui.Ui.IconBtn("\uE70D", () => Move(idx, 1), Tr ? "Aşağı" : "Down");
            Grid.SetColumn(sw, 1); Grid.SetColumn(up, 2); Grid.SetColumn(dn, 3);
            row.Children.Add(dot); row.Children.Add(sw); row.Children.Add(up); row.Children.Add(dn); _items.Children.Add(row);
        }

        // ---- Orta sütun: önizleme + düzen + konum ----
        var preview = Ui.Ui.Col(
            Ui.Ui.Row(Ui.Ui.Check(Loc.T("common.sample"), _useSample, v => { _useSample = v; Redraw(); }), Ui.Ui.Check(Loc.T("osd.enable"), App.Settings.OsdEnabled, Actions.SetOsd)),
            Ui.Ui.Round(new Border
            {
                Child = new Viewbox { Child = _screen, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Stretch },
                BorderBrush = Ui.Ui.B("Border"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 6)
            }, "RadiusSm"),
            _note);

        // Düzen grubu: etiketler solda, açılır liste ve ad kutusu aynı hizada; dört düğme eşit genişlikte tam satır
        var layouts = App.Settings.OsdLayouts.Select(x => x.Name).ToList();
        var layoutCombo = Ui.Ui.Combo(layouts, L.Name, n => { App.Settings.ActiveOsdLayout = n; App.Settings.Save(); Actions.Notify(); Rebuild(); }, 200);
        layoutCombo.Width = double.NaN; layoutCombo.HorizontalAlignment = HorizontalAlignment.Stretch; layoutCombo.Margin = new Thickness(0, 2, 0, 2);
        var layoutName = Ui.Ui.Input(L.Name, RenameLayout, 200);
        layoutName.Width = double.NaN; layoutName.HorizontalAlignment = HorizontalAlignment.Stretch; layoutName.Margin = new Thickness(0, 2, 0, 2);
        // Dört düğme açılır listenin tam altında, listenin genişliğinde 2×2 dizilir
        var actions = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        for (int i = 0; i < 2; i++)
        {
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        var actBtns = new[] { Ui.Ui.Btn(Tr ? "Yeni" : "New", NewLayout), Ui.Ui.Btn(Loc.T("common.delete"), DeleteLayout), Ui.Ui.Btn(Loc.T("common.import"), ImportLayout), Ui.Ui.Btn(Loc.T("common.export"), ExportLayout) };
        for (int i = 0; i < actBtns.Length; i++)
        {
            int col = i % 2, row = i / 2;
            actBtns[i].Padding = new Thickness(6, 5, 6, 5); actBtns[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            actBtns[i].Margin = new Thickness(0, 0, col == 0 ? 10 : 0, row == 0 ? 8 : 0);
            Grid.SetColumn(actBtns[i], col); Grid.SetRow(actBtns[i], row); actions.Children.Add(actBtns[i]);
        }
        var l1 = Ui.Ui.Text(Tr ? "Kayıtlı düzen" : "Saved layout", 14); l1.Margin = new Thickness(0, 2, 12, 2);
        var l2 = Ui.Ui.Text(Tr ? "Düzen adı" : "Layout name", 14); l2.Margin = new Thickness(0, 2, 12, 2);
        var form = new Grid();
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); form.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 3; i++) form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(l1, 0); Grid.SetColumn(layoutCombo, 1); Grid.SetRow(layoutCombo, 0);
        Grid.SetRow(actions, 1); Grid.SetColumn(actions, 1);
        Grid.SetRow(l2, 2); Grid.SetColumn(layoutName, 1); Grid.SetRow(layoutName, 2);
        form.Children.Add(l1); form.Children.Add(layoutCombo); form.Children.Add(actions); form.Children.Add(l2); form.Children.Add(layoutName);
        var layout = Ui.Ui.Group(Tr ? "Düzen" : "Layout", "\uE8FD", form);

        var corners = new[] { OsdCorner.TopLeft, OsdCorner.TopRight, OsdCorner.BottomLeft, OsdCorner.BottomRight };
        var cornerNames = Tr ? new[] { "Sol üst", "Sağ üst", "Sol alt", "Sağ alt" } : new[] { "Top left", "Top right", "Bottom left", "Bottom right" };
        var aligns = new[] { OsdAlign.Left, OsdAlign.Right, OsdAlign.Table };
        var alignNames = Tr ? new[] { "Sol", "Sağ", "Tablo" } : new[] { "Left", "Right", "Table" };
        var pos = Ui.Ui.Group(Tr ? "Konum" : "Position", "\uE81D",
            Ui.Ui.SettingRow(Tr ? "Köşe" : "Corner", Tr ? "Önizlemede sürükleyerek de ayarlanır" : "Also set by dragging in the preview",
                Ui.Ui.Combo(cornerNames, cornerNames[Math.Max(0, Array.IndexOf(corners, L.Corner))], v => { L.Corner = corners[Array.IndexOf(cornerNames, v)]; Changed(); }, 200)),
            Slider(Tr ? "Yatay boşluk" : "Horizontal margin", 0, 600, L.MarginX, v => L.MarginX = (int)v, "0"),
            Slider(Tr ? "Dikey boşluk" : "Vertical margin", 0, 400, L.MarginY, v => L.MarginY = (int)v, "0"));
        _midBody.Children.Add(Ui.Ui.Groups(preview, layout, pos));

        // ---- Sağ sütun: görünüm + kategori renkleri (tüm denetimler aynı genişlikte) ----
        var appear = Ui.Ui.Col(
            Ui.Ui.SettingRow(Tr ? "Stil" : "Style", Tr ? "Kompakt: kategori başına tek satır. Liste: her istatistik ayrı satır." : "Compact: one line per category. List: one line per statistic.",
                Ui.Ui.Combo(new[] { Tr ? "Kompakt" : "Compact", Tr ? "Liste" : "List" }, L.Style == OsdStyle.Compact ? (Tr ? "Kompakt" : "Compact") : (Tr ? "Liste" : "List"), v => { L.Style = v == (Tr ? "Kompakt" : "Compact") ? OsdStyle.Compact : OsdStyle.List; Changed(); }, 200)),
            Ui.Ui.SettingRow(Tr ? "Yazı tipi" : "Font", null, Ui.Ui.Combo(BuildFontOptions(), SelectedFontDisplay(), v =>
            {
                if (v == "Unispace Regular") { L.FontFamily = "pack://application:,,,/Fonts/#Unispace"; L.FontWeight = "Regular"; }
                else if (v == "Unispace Bold") { L.FontFamily = "pack://application:,,,/Fonts/#Unispace"; L.FontWeight = "Bold"; }
                else { L.FontFamily = v; L.FontWeight = ""; }
                Changed();
            }, 200)),
            Slider(Tr ? "Yazı boyutu" : "Font size", 8, 48, L.FontSize, v => L.FontSize = Math.Round(v), "0"),
            Slider(Tr ? "Genel ölçek" : "Scale", 0.5, 4, L.Scale, v => L.Scale = Math.Round(v, 2), "0.00"),
            Slider(Tr ? "Satır aralığı" : "Line spacing", 0.9, 2, L.LineSpacing, v => L.LineSpacing = Math.Round(v, 2), "0.00"),
            Ui.Ui.SettingRow(Tr ? "Yenileme sıklığı (ms)" : "Refresh interval (ms)", Tr ? "OSD'nin ne sıklıkla güncelleneceği" : "How often the OSD updates",
                Ui.Ui.Combo(new[] { 100, 250, 500, 1000, 2000, 5000 }, new[] { 100, 250, 500, 1000, 2000, 5000 }.Contains(App.Settings.OsdIntervalMs) ? App.Settings.OsdIntervalMs : 500,
                    v => { App.Settings.OsdIntervalMs = v; App.Settings.Save(); }, 200)),
            Slider(Tr ? "Yazı çerçevesi (px)" : "Text outline (px)", 0, 4, L.StrokeWidth, v => L.StrokeWidth = Math.Round(v, 1), "0.0"),
            Ui.Ui.SettingRow(Tr ? "Hizalama" : "Alignment", null,
                Ui.Ui.Combo(alignNames, alignNames[Math.Max(0, Array.IndexOf(aligns, L.Align))], v => { L.Align = aligns[Array.IndexOf(alignNames, v)]; Changed(); }, 200)),
            Ui.Ui.SettingRow(Tr ? "Değer yazısı rengi" : "Value text color", null, ColorInput(L.TextColor, v => L.TextColor = v)),
            Ui.Ui.SettingRow(Tr ? "Arka plan (#AARRGGBB)" : "Background (#AARRGGBB)", Tr ? "AA değeri saydamlığı belirler" : "AA sets the opacity", ColorInput(L.BackColor, v => L.BackColor = v)));
        var colors = Ui.Ui.Group(Tr ? "Kategori renkleri" : "Category colors", "\uE790",
            CatRow("GPU", "CatGpu", L.GpuColor, v => L.GpuColor = v), CatRow("CPU", "CatCpu", L.CpuColor, v => L.CpuColor = v),
            CatRow("RAM", "CatRam", L.RamColor, v => L.RamColor = v), CatRow(Tr ? "FPS / API etiketi" : "FPS / API label", "CatFps", L.FpsColor, v => L.FpsColor = v), CatRow(Tr ? "Saat" : "Time", "CatTime", L.TimeColor, v => L.TimeColor = v),
            CatRow(Tr ? "FPS değerleri" : "FPS values", "CatFps", L.FpsValueColor, v => L.FpsValueColor = v));
        _rightBody.Children.Add(Ui.Ui.Groups(appear, colors));
        _building = false; Redraw();
    }

    Grid Slider(string label, double min, double max, double value, Action<double> set, string fmt)
    {
        var val = Ui.Ui.Text(value.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture), 13, true); val.Width = 40; val.TextAlignment = TextAlignment.Right;
        var sl = Ui.Ui.Slide(min, max, value, v => { set(v); val.Text = v.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture); Changed(); }, 150);
        return Ui.Ui.SettingRow(label, null, Ui.Ui.Row(sl, val));
    }

    UIElement ColorInput(string value, Action<string> set)
    {
        var sw = Ui.Ui.Round(new Border { Width = 26, Height = 26, BorderBrush = Ui.Ui.B("Border"), BorderThickness = new Thickness(1) }, "RadiusSm");
        void Paint(string hex) { try { sw.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); } catch { sw.Background = Brushes.Transparent; } }
        Paint(value);
        return Ui.Ui.Row(sw, Ui.Ui.Input(value, v => { set(v); Paint(v); Changed(); }, 164));
    }

    UIElement CatRow(string label, string key, string value, Action<string> set)
    {
        var chip = Ui.Ui.Round(new Border { Width = 4, Height = 18, Background = Ui.Ui.B(key), Margin = new Thickness(0, 0, 10, 0) }, "RadiusXs");
        var t = Ui.Ui.Text(label, 14); var left = new StackPanel { Orientation = Orientation.Horizontal }; left.Children.Add(chip); left.Children.Add(t);
        var g = Ui.Ui.SettingRow("", null, ColorInput(value, set));
        return Replace(g, left);
    }
    static Grid Replace(Grid g, UIElement left) { g.Children.RemoveAt(0); Grid.SetColumn(left, 0); g.Children.Insert(0, left); left.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); return g; }

    List<string> BuildFontOptions()
    {
        var opts = new List<string> { "Unispace Regular", "Unispace Bold" };
        opts.AddRange(Fonts.SystemFontFamilies.Select(f => f.Source)
            .Where(s => !s.Equals("Unispace", StringComparison.OrdinalIgnoreCase))
            .OrderBy(x => x));
        return opts;
    }

    string SelectedFontDisplay()
    {
        if (L.FontFamily.StartsWith("pack://", StringComparison.OrdinalIgnoreCase) && L.FontFamily.Contains("Unispace", StringComparison.OrdinalIgnoreCase))
            return L.FontWeight.Equals("Regular", StringComparison.OrdinalIgnoreCase) ? "Unispace Regular" : "Unispace Bold";
        return L.FontFamily;
    }

    void Redraw()
    {
        _frame = OsdRenderer.Render(L, _useSample ? _sample : _preview ?? _live, Loc.Lang);
        _img.Source = _frame?.Image; _img.Visibility = _frame == null ? Visibility.Collapsed : Visibility.Visible;
        _note.Text = _frame == null ? (Tr ? "Gösterilecek veri yok." : "No data to show.") : (_useSample ? Loc.T("common.sample") + " · " : "") + $"{_frame.Width}×{_frame.Height} px";
        if (_frame != null) PlaceImage();
    }

    void PlaceImage()
    {
        double w = _frame!.Width / Shrink, h = _frame.Height / Shrink, mx = L.MarginX / Shrink, my = L.MarginY / Shrink;
        _img.Width = w; _img.Height = h;
        Canvas.SetLeft(_img, L.Corner is OsdCorner.TopRight or OsdCorner.BottomRight ? W - w - mx : mx);
        Canvas.SetTop(_img, L.Corner is OsdCorner.BottomLeft or OsdCorner.BottomRight ? H - h - my : my);
    }

    Point _grab;
    void Drag(object s, MouseEventArgs e)
    {
        if (!_img.IsMouseCaptured || _frame == null) return;
        var p = e.GetPosition(_screen); double w = _img.Width, h = _img.Height;
        double x = Math.Clamp(p.X - _grab.X, 0, W - w), y = Math.Clamp(p.Y - _grab.Y, 0, H - h);
        bool right = x + w / 2 > W / 2, bottom = y + h / 2 > H / 2;      // en yakın köşe
        L.Corner = (right, bottom) switch { (false, false) => OsdCorner.TopLeft, (true, false) => OsdCorner.TopRight, (false, true) => OsdCorner.BottomLeft, _ => OsdCorner.BottomRight };
        L.MarginX = (int)Math.Round((right ? W - w - x : x) * Shrink); L.MarginY = (int)Math.Round((bottom ? H - h - y : y) * Shrink);
        PlaceImage(); App.Settings.Save();
    }

    void Move(int i, int d)
    {
        int j = i + d; if (j < 0 || j >= L.Items.Count) return;
        (L.Items[i], L.Items[j]) = (L.Items[j], L.Items[i]); App.Settings.Save(); Actions.Notify(); Rebuild();
    }
    void NewLayout()
    {
        var c = L.Clone(); string b = c.Name, n = b; int k = 2;
        while (App.Settings.OsdLayouts.Any(x => x.Name == n)) n = $"{b} {k++}";
        c.Name = n; App.Settings.OsdLayouts.Add(c); App.Settings.ActiveOsdLayout = n; App.Settings.Save(); Actions.Notify(); Rebuild();
    }
    void DeleteLayout()
    {
        if (App.Settings.OsdLayouts.Count < 2) return;
        App.Settings.OsdLayouts.Remove(L); App.Settings.ActiveOsdLayout = App.Settings.OsdLayouts[0].Name; App.Settings.Save(); Actions.Notify(); Rebuild();
    }
    void RenameLayout(string n)
    {
        n = n.Trim(); if (n.Length == 0 || n == L.Name || App.Settings.OsdLayouts.Any(x => x.Name == n)) return;
        L.Name = n; App.Settings.ActiveOsdLayout = n; App.Settings.Save(); Rebuild();
    }
    void ExportLayout()
    {
        var d = new SaveFileDialog { Filter = "OSD (*.osd.json)|*.osd.json", FileName = L.Name + ".osd.json" };
        if (d.ShowDialog() == true) try { AppSettings.Export(d.FileName, L); } catch (Exception e) { App.Log.Error("OSD dışa aktarma", e); Ui.Dialog.Show(e.Message); }
    }
    void ImportLayout()
    {
        var d = new OpenFileDialog { Filter = "OSD (*.osd.json;*.json)|*.osd.json;*.json" };
        if (d.ShowDialog() != true) return;
        try
        {
            var l = AppSettings.Import<OsdLayout>(d.FileName) ?? throw new InvalidDataException();
            if (l.Items == null || l.Items.Count == 0) l.Items = OsdLayout.Default();
            string b = l.Name, n = b; int k = 2; while (App.Settings.OsdLayouts.Any(x => x.Name == n)) n = $"{b} {k++}";
            l.Name = n; App.Settings.OsdLayouts.Add(l); App.Settings.ActiveOsdLayout = n; App.Settings.Save(); Actions.Notify(); Rebuild();
        }
        catch (Exception e) { App.Log.Error("OSD içe aktarma", e); Ui.Dialog.Show(Tr ? "Geçersiz OSD dosyası." : "Invalid OSD file."); }
    }
}
