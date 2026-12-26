using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GpuKontrol.Osd;

public sealed record OsdFrame(BitmapSource Image, byte[] Pixels, int Width, int Height);

/// <summary>
/// OSD'nin TEK çizim ve yerleşim kodu. Önizleme ekranı bu bitmap'i gösterir, oyun içi OSD aynı bitmap'i
/// paylaşımlı bellekten alıp ekrana basar; bu yüzden ikisi birebir aynı görünür.
/// İki stil: Kompakt (kategori başına tek satır, RTSS benzeri) ve Liste (her istatistik ayrı satır).
/// </summary>
public static class OsdRenderer
{
    public const int MaxSize = 1024;
    static Color Parse(string s) { try { return (Color)ColorConverter.ConvertFromString(s); } catch { return Colors.White; } }

    // Gömülü yazı tipi: "pack://application:,,,/Fonts/#Unispace" tek başına FontFamily'ye verilirse WPF bunu
    // aile adı sanıp sessizce varsayılan yazı tipine düşer. Paket adresi taban URI + "./Fonts/#Aile"
    // biçiminde iki parça olarak verilmelidir.
    public static FontFamily Family(string s)
    {
        const string appRoot = "pack://application:,,,/";
        if (string.IsNullOrWhiteSpace(s)) return new FontFamily("Segoe UI");
        if (s.StartsWith(appRoot, StringComparison.OrdinalIgnoreCase))
            return new FontFamily(new Uri(appRoot), "./" + s[appRoot.Length..]);
        if (s.StartsWith("./", StringComparison.Ordinal)) return new FontFamily(new Uri(appRoot), s);
        if (s.StartsWith("/", StringComparison.Ordinal)) return new FontFamily(new Uri(appRoot), "." + s);
        return new FontFamily(s);
    }
    static SolidColorBrush Br(string s) => new(Parse(s));

    [ThreadStatic] static double _stroke;       // yazı çerçevesi kalınlığı (piksel)

    // Çerçeveli yazıda dolgu ve çerçeve AYNI vektör ana hattından çizilir; böylece harfin her yerinde eşit kalınlıkta kalır
    // (hazır DrawText ile çerçeve geometrisi farklı yuvarlandığı için kimi yerde çerçeve görünmüyordu).
    sealed record Run(string Text, Typeface Face, double Size, Brush Fill);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FormattedText, Run> Runs = new();

    // Oyun için sahne üretilirken dolu olur; önizlemede null.
    [ThreadStatic] static OsdSceneBuilder? _scene;
    internal static OsdAtlas Atlas => _atlas ??= new OsdAtlas();
    static OsdAtlas? _atlas;
    static FormattedText Mk(string s, Typeface face, double size, Brush b)
    {
        var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, b, 1.0);
        Runs.AddOrUpdate(t, new Run(s, face, size, b)); return t;
    }

    // Piksel fontta yerleşim ölçüleri de piksel fonttan gelir.
    static double W(this FormattedText t) => Runs.TryGetValue(t, out var r) && OsdPixelFont.Use(r.Face.FontFamily.Source)
        ? OsdPixelFont.Width(r.Text, r.Size) : t.WidthIncludingTrailingWhitespace;
    static double H(this FormattedText t) => Runs.TryGetValue(t, out var r) && OsdPixelFont.Use(r.Face.FontFamily.Source)
        ? OsdPixelFont.LineHeight(r.Size) : t.Height;

    static void Draw(DrawingContext dc, FormattedText text, Point at)
    {
        at = new Point(Math.Round(at.X), Math.Round(at.Y));        // tam piksele hizala: kenarlar kareden kareye oynamaz
        Runs.TryGetValue(text, out var run);
        if (_scene != null)
        {
            if (run != null) _scene.Text(run.Text, run.Face, run.Size, ((SolidColorBrush)run.Fill).Color, _stroke, at);
        }
        else if (run != null && OsdPixelFont.Use(run.Face.FontFamily.Source))
            Atlas.Paint(dc, run.Text, run.Face, run.Size, ((SolidColorBrush)run.Fill).Color, _stroke, at);
        else if (_stroke > 0 && run != null && text.BuildGeometry(at) is { } shape)
        {
            dc.DrawGeometry(null, new Pen(Brushes.Black, _stroke * 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, shape);
            dc.DrawGeometry(run.Fill, null, shape);                // dolgu çerçevenin iç yarısını kapatır; dışta tam _stroke px kalır
        }
        else dc.DrawText(text, at);
    }

    // Sütun genişlikleri yalnızca büyür: değer 99 ↔ 100 gibi değişince sütunlar ve bloklar kaymasın
    static readonly Dictionary<string, double[]> Held = new();
    static double[] Hold(string key, double[] cur)
    {
        if (Held.TryGetValue(key, out var old) && old.Length == cur.Length)
            for (int i = 0; i < cur.Length; i++) cur[i] = Math.Max(cur[i], old[i]);
        Held[key] = cur; return cur;
    }

    public static OsdFrame? Render(OsdLayout l, IOsdValues values, string lang)
    {
        _stroke = l.StrokeWidth <= 0 ? 0 : Math.Clamp(Math.Round(l.StrokeWidth, MidpointRounding.AwayFromZero), 1, 6);   // tam piksel
        return l.Style == OsdStyle.Compact ? RenderCompact(l, values, lang) : RenderList(l, values, lang);
    }

    /// <summary>Oyun için: resim yerine harf tablosu + dörtgen listesi. Yerleşim kodu önizlemeyle aynıdır.</summary>
    public static OsdScene? RenderScene(OsdLayout l, IOsdValues values, string lang)
    {
        for (int attempt = 0; ; attempt++)
        {
            var builder = new OsdSceneBuilder(Atlas);
            _scene = builder;
            try
            {
                var frame = Render(l, values, lang);
                if (Atlas.Full && attempt == 0) { Atlas.Reset(); continue; }   // yazı tipi/boyut değişimleriyle doldu
                return frame == null ? null : builder.Finish(frame.Width, frame.Height);
            }
            finally { _scene = null; }
        }
    }

    static void Panel(DrawingContext dc, Brush brush, Rect rect, double radius)
    {
        if (_scene != null) _scene.Rounded(((SolidColorBrush)brush).Color, rect, radius);
        else dc.DrawRoundedRectangle(brush, null, rect, radius, radius);
    }

    static void Graph(DrawingContext dc, double x, double y, double w, double h, float[] data, double size, Brush line, FormattedText label)
    {
        if (_scene == null) DrawGraph(dc, x, y, w, h, data, size, line, label);
        else if (Runs.TryGetValue(label, out var run))
            _scene.Graph(new Rect(x, y, w, h), ((SolidColorBrush)line).Color, run.Text, run.Face, run.Size, label.W(), label.H(), _stroke);
    }

    static OsdFrame Bake(DrawingVisual dv, int w, int h)
    {
        w = Math.Clamp(w, 1, MaxSize); h = Math.Clamp(h, 1, MaxSize);
        if (_scene != null) return new OsdFrame(null!, Array.Empty<byte>(), w, h);   // oyunda resim üretilmez
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv); bmp.Freeze();
        var px = new byte[w * h * 4]; bmp.CopyPixels(px, w * 4, 0);
        return new OsdFrame(bmp, px, w, h);
    }

    static float[]? GraphData(OsdLayout l, IOsdValues v)
    {
        if (!l.Items.Any(i => i.Visible && i.Stat == OsdStat.FrametimeGraph)) return null;
        var d = v.Frametimes(); return d is { Length: >= 2 } ? d : null;
    }

    // Grafiğin dikey ölçeği kare kare değişince tüm çizgi zıplıyor; ölçeği yavaş değişen bir "tutulan maksimum" ile sabitle.
    static double _graphMax = 20;
    /// <summary>Kare süresi grafiği: yalnızca çizgi ve sağda son değer.</summary>
    static void DrawGraph(DrawingContext dc, double x, double y, double w, double h, float[] data, double size, Brush line, FormattedText label)
    {
        // RTSS gibi sabit ölçek: 0-50 ms. Otomatik ölçek grafiği zıplatıyordu.
        const float max = 50f; double lastX = x, lastY = y + h;
        var fig = new PathFigure();
        for (int i = 0; i < data.Length; i++)
        {
            var p = new Point(x + 2 + (w - 4) * i / (data.Length - 1), y + h - 2 - (h - 4) * Math.Clamp(data[i] / max, 0, 1));
            if (i == 0) fig.StartPoint = p; else fig.Segments.Add(new LineSegment(p, true));
            lastX = p.X; lastY = p.Y;
        }
        dc.DrawGeometry(null, new Pen(line, 1.4) { LineJoin = PenLineJoin.Round }, new PathGeometry(new[] { fig }));
        // Etiket çizginin ucunu izlemesin; sabit köşede kalsın, zıplama azalsın.
        Draw(dc, label, new Point(Math.Max(x + 2, x + w - label.W() - 2), y + 2));
    }

    // ---------------------------------------------------------------- Kompakt stil
    enum Line { Time, Gpu, Mem, Cpu, Ram, Fps }
    static Line LineOf(OsdStat s) => s switch
    {
        OsdStat.VramTotal or OsdStat.Vram or OsdStat.GpuMemClock or OsdStat.GpuMemTemp or OsdStat.MemController => Line.Mem,
        OsdStat.CpuTemp or OsdStat.CpuUsage or OsdStat.CpuFreq or OsdStat.CpuPower or OsdStat.CpuCores => Line.Cpu,
        OsdStat.Ram or OsdStat.RamClock => Line.Ram,
        OsdStat.Fps or OsdStat.AvgFps or OsdStat.Low1 or OsdStat.Low01 or OsdStat.Frametime or OsdStat.FrametimeGraph => Line.Fps,
        OsdStat.Time => Line.Time,
        _ => Line.Gpu
    };

    static OsdFrame? RenderCompact(OsdLayout l, IOsdValues v, string lang)
    {
        double size = Math.Max(6, l.FontSize * l.Scale), usize = size * 0.46, pad = Math.Max(2, 3 * l.Scale), gap = size * 0.8, labGap = size * 0.6;
        var weight = string.IsNullOrEmpty(l.FontWeight) ? FontWeights.Bold : (l.FontWeight.Equals("Bold", StringComparison.OrdinalIgnoreCase) ? FontWeights.Bold : FontWeights.Normal);
        var face = new Typeface(Family(l.FontFamily), FontStyles.Normal, weight, FontStretches.Normal);
        if (OsdPixelFont.Use(l.FontFamily)) usize = Math.Round(size * 0.61);
        FormattedText Ft(string s, double sz, Brush b) => Mk(s, face, sz, b);
        Brush valueBrush = Br(l.TextColor), fpsBrush = Br(l.FpsValueColor);

        var lines = new Dictionary<Line, List<(OsdStat St, string Num, string Unit)>>(); string? time = null;
        foreach (var it in l.Items.Where(i => i.Visible))
        {
            if (it.Stat == OsdStat.Time) { time = v.Get(OsdStat.Time); continue; }
            if (it.Stat is OsdStat.FrametimeGraph or OsdStat.CpuCores) continue;
            var c = v.Compact(it.Stat); if (c == null) continue;
            var ln = LineOf(it.Stat); if (!lines.TryGetValue(ln, out var list)) lines[ln] = list = new(); list.Add((it.Stat, c.Value.Num, c.Value.Unit));
        }
        var gdata = GraphData(l, v);
        if (time == null && lines.Count == 0 && gdata == null) return null;

        string LabelOf(Line ln) => ln switch { Line.Gpu => "GPU", Line.Mem => "MEM", Line.Cpu => "CPU", Line.Ram => "RAM", _ => v.ApiName() };
        var order = new[] { Line.Gpu, Line.Mem, Line.Cpu, Line.Ram, Line.Fps }.Where(lines.ContainsKey).ToList();

        // Sütun ölçüleri: aynı sıradaki değerler satırlar arasında sağdan hizalanır
        int cols = order.Count == 0 ? 0 : order.Max(o => lines[o].Count);
        var numW = new double[cols]; var unitW = new double[cols];
        foreach (var o in order) for (int i = 0; i < lines[o].Count; i++)
        { numW[i] = Math.Max(numW[i], Ft(lines[o][i].Num, size, valueBrush).W()); unitW[i] = Math.Max(unitW[i], Ft(lines[o][i].Unit, usize, valueBrush).W()); }
        double labW = order.Count == 0 ? 0 : order.Max(o => Ft(LabelOf(o), size, valueBrush).W()) + labGap;
        string hk = $"{v.GetType().Name}|{l.Name}|{l.FontFamily}|{size}|c";
        var hn = Hold(hk + "n", numW); var hu = Hold(hk + "u", unitW); labW = Hold(hk + "l", new[] { labW })[0];
        numW = hn; unitW = hu;
        var cx = new double[cols + 1]; cx[0] = labW;
        for (int i = 0; i < cols; i++) cx[i + 1] = cx[i] + numW[i] + 3 + unitW[i] + gap;
        double linesW = cols == 0 ? 0 : cx[cols] - gap;

        double rowH = Ft("0", size, valueBrush).H() * Math.Max(0.8, l.LineSpacing);
        double gh = gdata != null ? size * 2.6 : 0, gw = Math.Min(MaxSize - 2 * pad, Math.Max(linesW * 0.6, size * 16));
        FormattedText? timeFt = time == null ? null : Ft(time, size, Br(l.TimeColor));
        double w = Math.Max(Math.Max(linesW, timeFt?.W() ?? 0), gdata != null ? gw : 0) + 2 * pad;
        double timeGap = timeFt != null && order.Count > 0 ? rowH * 0.7 : 0;      // saat ile telemetri arası dikey boşluk
        double h = 2 * pad + (timeFt != null ? rowH : 0) + timeGap + order.Count * rowH + (gdata != null ? gh + 4 : 0);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (Parse(l.BackColor).A > 0) Panel(dc, Br(l.BackColor), new Rect(0, 0, Math.Min(w, MaxSize), Math.Min(h, MaxSize)), 4 * l.Scale);
            double y = pad;
            if (timeFt != null) { Draw(dc, timeFt, new Point(pad, y)); y += rowH + timeGap; }
            foreach (var o in order)
            {
                var items = lines[o]; var labBrush = Br(l.ColorOf(items[0].St));
                Draw(dc, Ft(LabelOf(o), size, labBrush), new Point(pad, y));
                for (int i = 0; i < items.Count; i++)
                {
                    var vb = o == Line.Fps ? fpsBrush : valueBrush; var num = Ft(items[i].Num, size, vb);
                    Draw(dc, num, new Point(pad + cx[i] + numW[i] - num.W(), y));
                    if (items[i].Unit.Length > 0) Draw(dc, Ft(items[i].Unit, usize, vb), new Point(pad + cx[i] + numW[i] + 3, y + size * 0.12));
                }
                y += rowH;
            }
            if (gdata != null)
            {
                var lineBrush = Br(l.ColorOf(OsdStat.Frametime));
                Graph(dc, pad, y + 2, gw, gh, gdata, size, lineBrush, Ft($"{gdata[^1]:0.0} ms", usize, lineBrush));
            }
        }
        return Bake(dv, (int)Math.Ceiling(w), (int)Math.Ceiling(h));
    }

    // ---------------------------------------------------------------- Liste stili
    static OsdFrame? RenderList(OsdLayout l, IOsdValues values, string lang)
    {
        var rows = l.Items.Where(i => i.Visible)
            .Select(i => (i.Stat, Label: i.CustomLabel ?? OsdLabels.Of(i.Stat, lang), Value: values.Get(i.Stat)))
            .Where(r => r.Value != null).Select(r => (r.Stat, r.Label, Value: r.Value!)).ToList();
        var gdata = GraphData(l, values);
        if (rows.Count == 0 && gdata == null) return null;

        double size = Math.Max(6, l.FontSize * l.Scale), pad = 8 * l.Scale, gap = 14 * l.Scale;
        var weight = string.IsNullOrEmpty(l.FontWeight) ? FontWeights.Normal : (l.FontWeight.Equals("Bold", StringComparison.OrdinalIgnoreCase) ? FontWeights.Bold : FontWeights.Normal);
        var face = new Typeface(Family(l.FontFamily), FontStyles.Normal, weight, FontStretches.Normal);
        var text = Br(l.TextColor);
        FormattedText Ft(string s, Brush b) => Mk(s, face, size, b);

        var lab = rows.Select(r => Ft(r.Label + (l.Align == OsdAlign.Table ? "" : ":"), Br(l.ColorOf(r.Stat)))).ToList();
        var val = rows.Select(r => Ft(r.Value, text)).ToList();
        double labW = lab.Count == 0 ? 0 : lab.Max(x => x.W()), valW = val.Count == 0 ? 0 : val.Max(x => x.W());
        double lineH = lab.Count == 0 ? 0 : Math.Max(lab.Max(x => x.H()), val.Max(x => x.H())) * l.LineSpacing;
        double inner = lab.Count == 0 ? 0 : l.Align == OsdAlign.Table ? labW + gap + valW
            : lab.Zip(val, (a, b) => a.W() + 6 * l.Scale + b.W()).Max();
        var hl = Hold($"{values.GetType().Name}|{l.Name}|{l.FontFamily}|{size}|{l.Align}|l", new[] { labW, valW, inner });
        labW = hl[0]; valW = hl[1]; inner = hl[2];
        double gh = gdata != null ? size * 2.6 : 0, gw = Math.Max(inner, size * 14);
        int timeIdx = rows.FindIndex(r => r.Stat == OsdStat.Time); double timeGap = timeIdx >= 0 && timeIdx < rows.Count - 1 ? lineH * 0.7 : 0;
        double w = Math.Max(inner, gdata != null ? gw : 0) + 2 * pad, h = rows.Count * lineH + timeGap + 2 * pad + (gdata != null ? gh + 6 * l.Scale : 0);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            Panel(dc, Br(l.BackColor), new Rect(0, 0, Math.Min(w, MaxSize), Math.Min(h, MaxSize)), 6 * l.Scale);
            for (int i = 0; i < rows.Count; i++)
            {
                double y = pad + i * lineH + (timeIdx >= 0 && i > timeIdx ? timeGap : 0);
                switch (l.Align)
                {
                    case OsdAlign.Table:
                        Draw(dc, lab[i], new Point(pad, y)); Draw(dc, val[i], new Point(w - pad - val[i].W(), y)); break;
                    case OsdAlign.Left:
                        Draw(dc, lab[i], new Point(pad, y)); Draw(dc, val[i], new Point(pad + lab[i].W() + 6 * l.Scale, y)); break;
                    default:
                        double total = lab[i].W() + 6 * l.Scale + val[i].W(), x = w - pad - total;
                        Draw(dc, lab[i], new Point(x, y)); Draw(dc, val[i], new Point(x + lab[i].W() + 6 * l.Scale, y)); break;
                }
            }
            if (gdata != null)
            {
                var lb = Br(l.ColorOf(OsdStat.Frametime)); var smallFace = Ft($"{gdata[^1]:0.0} ms", lb);
                Graph(dc, pad, pad + rows.Count * lineH + timeGap + 2 * l.Scale, w - 2 * pad, gh, gdata, size, lb, smallFace);
            }
        }
        return Bake(dv, (int)Math.Ceiling(w), (int)Math.Ceiling(h));
    }
}
