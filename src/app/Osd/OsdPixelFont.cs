using System.IO.Compression;
using System.Windows;

namespace GpuKontrol.Osd;

/// <summary>
/// Unispace Bold harfleri önceden çizilmiş olarak gelir (Fonts/osd-glyphs.bin): yalnızca dikey hinting, gri kenar yumuşatma.
/// Çalışma anında rasterleştirme yapılmaz; her bilgisayarda aynı pikseller çıkar. 18 px, RTSS görünümüne karşılık gelir.
/// </summary>
internal static class OsdPixelFont
{
    readonly record struct Bitmap(int W, int H, int Left, int Top, byte[] Alpha);
    static Dictionary<(int, char), Bitmap>? _all;

    static Dictionary<(int, char), Bitmap> All => _all ??= Load();
    static Dictionary<(int, char), Bitmap> Load()
    {
        using var res = Application.GetResourceStream(new Uri("pack://application:,,,/Fonts/osd-glyphs.bin")).Stream;
        using var data = new MemoryStream();
        using (var z = new DeflateStream(res, CompressionMode.Decompress)) z.CopyTo(data);
        data.Position = 0;
        using var r = new BinaryReader(data);
        var d = new Dictionary<(int, char), Bitmap>();
        while (data.Position < data.Length)
        {
            int size = r.ReadByte(); char ch = (char)r.ReadUInt16();
            int w = r.ReadByte(), h = r.ReadByte(), left = r.ReadSByte(), top = r.ReadSByte();
            d[(size, ch)] = new Bitmap(w, h, left, top, r.ReadBytes(w * h));
        }
        return d;
    }

    // RTSS görüntüsünden ölçüldü: kenar pikselleri doğrusal kapsamadan daha dolu basılıyor.
    static readonly byte[] Edge = Enumerable.Range(0, 256).Select(a => (byte)Math.Round(255 * Math.Pow(a / 255.0, 0.45))).ToArray();

    public static bool Use(string family) => family.Contains("Unispace", StringComparison.OrdinalIgnoreCase);
    static int Px(double size) => Math.Clamp((int)Math.Round(size), 8, 64);
    public static int Advance(double size) => (int)Math.Round(Px(size) * 0.611);
    public static int LineHeight(double size) => (int)Math.Round(Px(size) * 1.12);
    public static int Width(string s, double size) => s.Length * Advance(size);

    /// <summary>Harfi w*h maskesine yazar; (pad, pad) satır kutusunun sol üstü, taban çizgisi pad + boyut.</summary>
    public static byte[] Render(char ch, double size, int w, int h, int pad)
    {
        var mask = new byte[w * h];
        int px = Px(size);
        if (ch == ' ') return mask;
        if (!All.TryGetValue((px, ch), out var g) && !All.TryGetValue((px, '?'), out g)) return mask;
        for (int y = 0; y < g.H; y++)
            for (int x = 0; x < g.W; x++)
            {
                int dx = pad + g.Left + x, dy = pad + px - g.Top + y;
                if (dx >= 0 && dx < w && dy >= 0 && dy < h) mask[dy * w + dx] = Edge[g.Alpha[y * g.W + x]];
            }
        return mask;
    }
}
