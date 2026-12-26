using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GpuKontrol.Osd;

/// <summary>native/common/osd_shared.h içindeki GkQuad ile aynı düzen.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct OsdQuad
{
    public short X, Y, W, H, U, V;
    public uint Color;    // 0xAARRGGBB, önceden çarpılmış
    public uint Flags;    // 1: grafiğin son noktasını izler
}

/// <summary>Oyun içi DLL'e giden sahne: dörtgenler ve grafik alanı. Resim gönderilmez.</summary>
public sealed record OsdScene(OsdQuad[] Quads, int Width, int Height,
    int GraphX, int GraphY, int GraphW, int GraphH, uint GraphColor, int LabelW, int LabelH);

/// <summary>Harf tablosu: her harf (yazı tipi, boyut, çerçeve) bir kez WPF ile çizilir, sonra hep yeniden kullanılır.</summary>
internal sealed class OsdAtlas
{
    public const int Size = 1024;                       // GK_ATLAS
    public readonly record struct Sprite(int U, int V, int W, int H);
    public readonly record struct Glyph(Sprite Fill, Sprite Outline, double Advance, int Pad);

    public byte[] Pixels { get; } = new byte[Size * Size * 4];
    public int Version { get; private set; } = Environment.TickCount | 1;   // uygulama yeniden açılınca DLL tabloyu yeniler
    public bool Full { get; private set; }

    readonly Dictionary<(string Face, int Weight, double Size, double Stroke, char Ch), Glyph> _glyphs = new();
    readonly Dictionary<int, Sprite> _circles = new();
    int _x, _y, _row;

    public OsdAtlas() => Reset();

    public void Reset()
    {
        _glyphs.Clear(); _circles.Clear(); Array.Clear(Pixels); Full = false;
        for (int y = 0; y < 4; y++) Array.Fill(Pixels, (byte)255, y * Size * 4, 4 * 4);   // beyaz alan: düz dolgular
        _x = 5; _y = 0; _row = 4; Version++;
    }

    Sprite Add(Visual v, int w, int h)
    {
        if (_x + w > Size) { _x = 0; _y += _row + 1; _row = 0; }
        if (w > Size || _y + h > Size) { Full = true; return default; }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var px = new byte[w * h * 4]; bmp.CopyPixels(px, w * 4, 0);
        for (int r = 0; r < h; r++) Buffer.BlockCopy(px, r * w * 4, Pixels, ((_y + r) * Size + _x) * 4, w * 4);
        var s = new Sprite(_x, _y, w, h);
        _x += w + 1; _row = Math.Max(_row, h); Version++;
        return s;
    }

    public Glyph Get(char ch, Typeface face, double size, double stroke)
    {
        var key = (face.FontFamily.Source, face.Weight.ToOpenTypeWeight(), size, stroke, ch);
        if (_glyphs.TryGetValue(key, out var g)) return g;
        if (OsdPixelFont.Use(face.FontFamily.Source))
        {
            int r = (int)Math.Round(stroke), pp = r + 2, step = OsdPixelFont.Advance(size);
            int gw = step + 2 * pp, gh = OsdPixelFont.LineHeight(size) + 2 * pp;
            var mask = OsdPixelFont.Render(ch, size, gw, gh, pp);
            var edge = r > 0 ? Add(Dilate(mask, gw, gh, r), gw, gh) : default;
            g = new Glyph(Add(mask, gw, gh), edge, step, pp);
            if (!Full) _glyphs[key] = g;
            return g;
        }
        var text = new FormattedText(ch.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, 1.0);
        double adv = text.WidthIncludingTrailingWhitespace;
        int p = (int)Math.Ceiling(stroke) + 2, w = (int)Math.Ceiling(adv) + 2 * p, h = (int)Math.Ceiling(text.Height) + 2 * p;
        var fill = new DrawingVisual(); var outline = new DrawingVisual();
        var shape = stroke > 0 ? text.BuildGeometry(new Point(p, p)) : null;
        using (var dc = fill.RenderOpen())
        {
            if (shape != null) dc.DrawGeometry(Brushes.White, null, shape); else dc.DrawText(text, new Point(p, p));
        }
        Sprite line = default;
        if (shape != null)
        {
            using (var dc = outline.RenderOpen())
                dc.DrawGeometry(null, new Pen(Brushes.White, stroke * 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, shape);
            line = Add(outline, w, h);
        }
        g = new Glyph(Add(fill, w, h), line, adv, p);
        if (!Full) _glyphs[key] = g;
        return g;
    }

    /// <summary>Kontur: harf her yöne r piksele kadar kaydırılıp üst üste bindirilir; köşeler ve geçişler yumuşak kalır.</summary>
    static byte[] Dilate(byte[] a, int w, int h, int r)
    {
        var o = new byte[a.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double open = 1;   // arka planın görünen kısmı
                for (int j = -r; j <= r; j++)
                    for (int i = -r; i <= r; i++)
                        if (i * i + j * j <= r * r + r && x - i >= 0 && x - i < w && y - j >= 0 && y - j < h)
                            open *= 1 - a[(y - j) * w + x - i] / 255.0;
                o[y * w + x] = (byte)Math.Round(255 * (1 - open));
            }
        return o;
    }

    Sprite Add(byte[] alpha, int w, int h)
    {
        if (_x + w > Size) { _x = 0; _y += _row + 1; _row = 0; }
        if (w > Size || _y + h > Size) { Full = true; return default; }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) Pixels.AsSpan(((_y + y) * Size + _x + x) * 4, 4).Fill(alpha[y * w + x]);   // önceden çarpılmış beyaz
        var s = new Sprite(_x, _y, w, h);
        _x += w + 1; _row = Math.Max(_row, h); Version++;
        return s;
    }

    /// <summary>Önizleme: oyundaki harflerin aynısını aynı konumlara basar.</summary>
    public void Paint(DrawingContext dc, string s, Typeface face, double size, Color c, double stroke, Point at)
    {
        if (Full) Reset();
        for (int pass = stroke > 0 ? 0 : 1; pass < 2; pass++)
        {
            double pen = 0;
            foreach (char ch in s)
            {
                var g = Get(ch, face, size, stroke);
                var sp = pass == 0 ? g.Outline : g.Fill;
                var col = pass == 0 ? Colors.Black : c;
                if (sp.W > 0)
                {
                    var px = new byte[sp.W * sp.H * 4];
                    for (int y = 0; y < sp.H; y++)
                        for (int x = 0; x < sp.W; x++)
                        {
                            int k = Pixels[((sp.V + y) * Size + sp.U + x) * 4 + 3] * col.A / 255, i = (y * sp.W + x) * 4;
                            px[i] = (byte)(col.B * k / 255); px[i + 1] = (byte)(col.G * k / 255); px[i + 2] = (byte)(col.R * k / 255); px[i + 3] = (byte)k;
                        }
                    dc.DrawImage(BitmapSource.Create(sp.W, sp.H, 96, 96, PixelFormats.Pbgra32, null, px, sp.W * 4),
                        new Rect(at.X + pen - g.Pad, at.Y - g.Pad, sp.W, sp.H));
                }
                pen += g.Advance;
            }
        }
    }

    /// <summary>Yuvarlak köşeler için yarıçapı r olan daire; dört çeyreği dört köşedir.</summary>
    public Sprite Circle(int r)
    {
        if (_circles.TryGetValue(r, out var s)) return s;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) dc.DrawEllipse(Brushes.White, null, new Point(r, r), r, r);
        s = Add(v, 2 * r, 2 * r);
        if (!Full) _circles[r] = s;
        return s;
    }
}

/// <summary>Yerleşim kodunun çizim çağrılarını dörtgen listesine çevirir.</summary>
internal sealed class OsdSceneBuilder(OsdAtlas atlas)
{
    const int Max = 2048;                               // GK_QUADS_MAX
    readonly List<OsdQuad> _quads = new();
    int _gx, _gy, _gw, _gh, _lw, _lh; uint _gcolor;

    static uint Premul(Color c) => (uint)c.A << 24 | (uint)(c.R * c.A / 255) << 16 | (uint)(c.G * c.A / 255) << 8 | (uint)(c.B * c.A / 255);

    void Add(double x, double y, int w, int h, int u, int v, uint color, uint flags = 0)
    {
        if (w <= 0 || h <= 0 || _quads.Count >= Max) return;
        _quads.Add(new OsdQuad { X = (short)x, Y = (short)y, W = (short)w, H = (short)h, U = (short)u, V = (short)v, Color = color, Flags = flags });
    }

    public void Text(string s, Typeface face, double size, Color color, double stroke, Point at, uint flags = 0)
    {
        double x0 = Math.Round(at.X), y0 = Math.Round(at.Y);
        for (int pass = stroke > 0 ? 0 : 1; pass < 2; pass++)     // önce tüm çerçeveler, sonra tüm dolgular
        {
            double pen = 0;
            foreach (char ch in s)
            {
                var g = atlas.Get(ch, face, size, stroke);
                var sp = pass == 0 ? g.Outline : g.Fill;
                Add(x0 + Math.Round(pen) - g.Pad, y0 - g.Pad, sp.W, sp.H, sp.U, sp.V, pass == 0 ? 0xFF000000 : Premul(color), flags);
                pen += g.Advance;
            }
        }
    }

    void Solid(double x, double y, double w, double h, uint color) => Add(x, y, (int)w, (int)h, 0, 0, color);

    public void Rounded(Color color, Rect rect, double radius)
    {
        if (color.A == 0) return;
        uint c = Premul(color);
        double x = Math.Round(rect.X), y = Math.Round(rect.Y), w = Math.Round(rect.Width), h = Math.Round(rect.Height);
        int r = (int)Math.Min(Math.Round(radius), Math.Min(w, h) / 2);
        if (r < 1) { Solid(x, y, w, h, c); return; }
        var s = atlas.Circle(r);
        if (s.W == 0) return;
        Add(x, y, r, r, s.U, s.V, c); Add(x + w - r, y, r, r, s.U + r, s.V, c);
        Add(x, y + h - r, r, r, s.U, s.V + r, c); Add(x + w - r, y + h - r, r, r, s.U + r, s.V + r, c);
        Solid(x + r, y, w - 2 * r, r, c); Solid(x, y + r, w, h - 2 * r, c); Solid(x + r, y + h - r, w - 2 * r, r, c);
    }

    /// <summary>Çizgiyi DLL her karede çizer; "x ms" yazısı çizginin ucunu izler.</summary>
    public void Graph(Rect area, Color line, string label, Typeface face, double size, double labelWidth, double labelHeight, double stroke)
    {
        _gx = (int)Math.Round(area.X); _gy = (int)Math.Round(area.Y); _gw = (int)Math.Round(area.Width); _gh = (int)Math.Round(area.Height);
        _gcolor = (uint)line.A << 24 | (uint)line.R << 16 | (uint)line.G << 8 | line.B;
        _lw = (int)Math.Ceiling(labelWidth); _lh = (int)Math.Ceiling(labelHeight);
        Text(label, face, size, line, stroke, new Point(0, 0), flags: 1);
    }

    public OsdScene Finish(int width, int height) => new(_quads.ToArray(), width, height, _gx, _gy, _gw, _gh, _gcolor, _lw, _lh);
}
