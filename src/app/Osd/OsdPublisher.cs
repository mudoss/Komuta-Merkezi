using GpuKontrol.Core;

namespace GpuKontrol.Osd;

/// <summary>OSD sahnesini oyun içi DLL'lerin okuduğu paylaşımlı belleğe yazar (native/common/osd_shared.h ile aynı düzen).</summary>
internal sealed unsafe class OsdPublisher : IDisposable
{
    const int Header = 60, QuadBytes = 20, QuadsMax = 2048;   // başlık: 15 adet int32
    const int AtlasOffset = Header + QuadsMax * QuadBytes;
    const int AtlasBytes = OsdAtlas.Size * OsdAtlas.Size * 4;
    readonly SharedBlock _block = SharedBlock.Create(@"Local\GpuKontrol.Osd.v3", AtlasOffset + AtlasBytes);
    int _written;

    public void Publish(OsdScene? s, OsdAtlas atlas, OsdLayout l)
    {
        int* h = (int*)_block.Ptr;
        int seq = Volatile.Read(ref h[0]);
        Interlocked.Exchange(ref h[0], seq | 1);                   // tek sayı: yazılıyor
        if (s == null) { h[2] = 0; h[3] = 0; h[7] = 0; h[10] = 0; }
        else
        {
            if (_written != atlas.Version)                         // tablo yalnızca yeni harf eklenince kopyalanır
            {
                fixed (byte* src = atlas.Pixels) Buffer.MemoryCopy(src, _block.Ptr + AtlasOffset, AtlasBytes, AtlasBytes);
                _written = atlas.Version;
            }
            h[1] = atlas.Version; h[2] = s.Width; h[3] = s.Height;
            h[4] = (l.Corner is OsdCorner.TopRight or OsdCorner.BottomRight ? 1 : 0) | (l.Corner is OsdCorner.BottomLeft or OsdCorner.BottomRight ? 2 : 0);
            h[5] = l.MarginX; h[6] = l.MarginY;
            h[7] = s.Quads.Length;
            h[8] = s.GraphX; h[9] = s.GraphY; h[10] = s.GraphW; h[11] = s.GraphH;
            h[12] = unchecked((int)s.GraphColor); h[13] = s.LabelW; h[14] = s.LabelH;
            fixed (OsdQuad* q = s.Quads) Buffer.MemoryCopy(q, _block.Ptr + Header, QuadsMax * QuadBytes, s.Quads.Length * QuadBytes);
        }
        Volatile.Write(ref h[0], (seq | 1) + 1);                   // çift sayı: tamam
    }
    public void Dispose() => _block.Dispose();
}
