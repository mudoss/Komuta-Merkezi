namespace GpuKontrol.Osd;

public enum OsdStat
{
    Fps, AvgFps, Low1, Low01, Frametime,
    GpuTemp, GpuJunction, GpuMemTemp, GpuUsage, GpuClock, GpuMemClock, GpuVoltage, GpuPower, Vram, Fan, MemController,
    CpuTemp, CpuUsage, CpuCores, CpuFreq, Ram, CpuPower, Time, FrametimeGraph,
    FanPercent, VramTotal, RamClock      // yeni değerler sona eklenir (kayıtlı düzenlerle uyum)
}
public enum OsdCategory { Time, Fps, Gpu, Cpu, Ram }
public enum OsdStyle { Compact, List }   // Compact: kategori başına tek satır (RTSS benzeri); List: her istatistik ayrı satır
public enum OsdAlign { Left, Right, Table }
public enum OsdCorner { TopLeft, TopRight, BottomLeft, BottomRight }

public sealed class OsdItem
{
    public OsdStat Stat { get; set; }
    public bool Visible { get; set; }
    public string? CustomLabel { get; set; }
}

/// <summary>Kaydedilebilir, içe/dışa aktarılabilir OSD düzeni. Önizleme ve oyun aynı düzeni kullanır.</summary>
public sealed class OsdLayout
{
    public string Name { get; set; } = "Varsayılan";
    public string FontFamily { get; set; } = "Segoe UI";
    public string FontWeight { get; set; } = "";          // "" = stile göre otomatik (Kompakt: Bold, Liste: Normal)
    public double FontSize { get; set; } = 16;
    public double Scale { get; set; } = 1.0;               // oyun çözünürlüğüne göre genel ölçek
    public string TextColor { get; set; } = "#FFFFFFFF";        // değer yazısı
    public string LabelColor { get; set; } = "#FFA0A0A0";       // (eski düzenlerle uyum için tutuldu; etiketler kategori rengiyle çizilir)
    // Kategori renkleri (pano/izleme ile aynı): GPU kırmızı, CPU mavi, RAM mor, FPS yeşil, saat nötr
    public string GpuColor { get; set; } = "#FFFF5A5F";
    public string CpuColor { get; set; } = "#FF4DA3FF";
    public string RamColor { get; set; } = "#FFB07CFF";
    public string FpsColor { get; set; } = "#FF3FD08A";
    public string TimeColor { get; set; } = "#FFD0D4DC";
    public string BackColor { get; set; } = "#99000000";   // saydamlık burada (alfa)
    public double LineSpacing { get; set; } = 1.15;
    public double StrokeWidth { get; set; }                  // 0 = çerçeve yok
    public OsdStyle Style { get; set; } = OsdStyle.List;     // eski düzenler Liste olarak kalır
    public string FpsValueColor { get; set; } = "#FFFFFFFF";   // kompakt stilde FPS ve kare süresi değerleri
    public OsdAlign Align { get; set; } = OsdAlign.Table;
    public OsdCorner Corner { get; set; } = OsdCorner.TopLeft;
    public int MarginX { get; set; } = 20;
    public int MarginY { get; set; } = 20;
    public List<OsdItem> Items { get; set; } = Default();

    static readonly OsdStat[] On = { OsdStat.Fps, OsdStat.Frametime, OsdStat.GpuTemp, OsdStat.GpuJunction, OsdStat.GpuUsage, OsdStat.GpuClock, OsdStat.Vram, OsdStat.CpuUsage, OsdStat.Ram };
    public static List<OsdItem> Default() => Enum.GetValues<OsdStat>().Select(s => new OsdItem { Stat = s, Visible = On.Contains(s) }).ToList();

    public static OsdCategory CategoryOf(OsdStat s) => s switch
    {
        OsdStat.Time => OsdCategory.Time,
        OsdStat.Fps or OsdStat.AvgFps or OsdStat.Low1 or OsdStat.Low01 or OsdStat.Frametime or OsdStat.FrametimeGraph => OsdCategory.Fps,
        OsdStat.CpuTemp or OsdStat.CpuUsage or OsdStat.CpuCores or OsdStat.CpuFreq or OsdStat.CpuPower => OsdCategory.Cpu,
        OsdStat.Ram or OsdStat.RamClock => OsdCategory.Ram,
        _ => OsdCategory.Gpu
    };
    public string ColorOf(OsdStat s) => CategoryOf(s) switch { OsdCategory.Gpu => GpuColor, OsdCategory.Cpu => CpuColor, OsdCategory.Ram => RamColor, OsdCategory.Fps => FpsColor, _ => TimeColor };
    public static string BrushKey(OsdCategory c) => c switch { OsdCategory.Gpu => "CatGpu", OsdCategory.Cpu => "CatCpu", OsdCategory.Ram => "CatRam", OsdCategory.Fps => "CatFps", _ => "CatTime" };

    public OsdLayout Clone() => System.Text.Json.JsonSerializer.Deserialize<OsdLayout>(System.Text.Json.JsonSerializer.Serialize(this))!;
}
