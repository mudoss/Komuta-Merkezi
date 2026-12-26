using System.Globalization;
using GpuKontrol.Core;
using GpuKontrol.Monitoring;

namespace GpuKontrol.Osd;

public interface IOsdValues
{
    string? Get(OsdStat stat);
    /// <summary>Kompakt stil için (sayı, birim) çifti; veri yoksa null.</summary>
    (string Num, string Unit)? Compact(OsdStat stat);
    /// <summary>Son kare süreleri (ms); veri yoksa null.</summary>
    float[]? Frametimes();
    /// <summary>Oyunun grafik API adı (D3D12, D3D11, OpenGL...).</summary>
    string ApiName();
}

/// <summary>Gerçek sensör ve kare verisi. Veri yoksa null döner; satır oyunda hiç gösterilmez (uydurma değer yok).</summary>
internal sealed class LiveOsdValues : IOsdValues
{
    readonly SensorHub _hub; readonly GameLink _link;
    public LiveOsdValues(SensorHub hub, GameLink link) { _hub = hub; _link = link; }
    static readonly CultureInfo C = CultureInfo.InvariantCulture;
    public string ApiName() => _link.ApiName;
    public float[]? Frametimes() => _link.Frames();
    public (string Num, string Unit)? Compact(OsdStat s)
    {
        switch (s)
        {
            case OsdStat.Vram: return _hub.Find(SensorRole.VramUsed)?.Value is float u ? (u.ToString("0", C), "MB") : null;
            case OsdStat.Ram: return _hub.Find(SensorRole.RamUsed)?.Value is float r ? ((r * 1024).ToString("0", C), "MB") : null;
            case OsdStat.Fan: return _hub.Find(SensorRole.GpuFanRpm)?.Value is float rpm ? (rpm.ToString("0", C), "RPM") : null;
            case OsdStat.CpuCores or OsdStat.Time or OsdStat.FrametimeGraph: return null;
            case OsdStat.AvgFps or OsdStat.Low1 or OsdStat.Low01:
                bool tr = Loc.Lang == "tr";
                var g = Get(s); return g == null ? null : (g, s == OsdStat.AvgFps ? (tr ? "ORT" : "AVG") : s == OsdStat.Low1 ? (tr ? "%1L" : "1%L") : (tr ? "%0,1L" : "0.1%L"));
            case OsdStat.Fps: var f = Get(s); return f == null ? null : (f, "FPS");
        }
        var t = Get(s); if (t == null) return null;
        int i = t.IndexOf(' '); return i < 0 ? (t, "") : (t[..i], t[(i + 1)..]);
    }
    string? V(SensorRole r, string fmt, string unit) => _hub.Find(r)?.Value is float v ? v.ToString(fmt, C) + unit : null;

    public string? Get(OsdStat s)
    {
        switch (s)
        {
            case OsdStat.Fps or OsdStat.AvgFps or OsdStat.Low1 or OsdStat.Low01 or OsdStat.Frametime:
                var f = _link.Read();
                if (!f.Active) return null;
                return s switch
                {
                    OsdStat.Fps => f.Fps.ToString("0", C), OsdStat.AvgFps => f.AvgFps.ToString("0", C),
                    OsdStat.Low1 => f.Low1.ToString("0", C), OsdStat.Low01 => f.Low01.ToString("0", C),
                    _ => f.FrametimeMs.ToString("0.0", C) + " ms"
                };
            case OsdStat.GpuTemp: return V(SensorRole.GpuEdgeTemp, "0", " °C");
            case OsdStat.GpuJunction: return V(SensorRole.GpuJunctionTemp, "0", " °C");
            case OsdStat.GpuMemTemp: return V(SensorRole.GpuMemoryTemp, "0", " °C");
            case OsdStat.GpuUsage: return V(SensorRole.GpuUsage, "0", " %");
            case OsdStat.GpuClock: return V(SensorRole.GpuCoreClock, "0", " MHz");
            case OsdStat.GpuMemClock: return V(SensorRole.GpuMemoryClock, "0", " MHz");
            case OsdStat.GpuVoltage: return V(SensorRole.GpuVoltage, "0.000", " V");
            case OsdStat.GpuPower: return V(SensorRole.GpuPower, "0", " W");
            case OsdStat.MemController: return V(SensorRole.GpuMemoryControllerUsage, "0", " %");
            case OsdStat.Vram:
                if (_hub.Find(SensorRole.VramUsed)?.Value is not float u) return null;
                return _hub.Find(SensorRole.VramTotal)?.Value is float t ? $"{u / 1024:0.0} / {t / 1024:0.0} GB" : $"{u / 1024:0.0} GB";
            case OsdStat.FanPercent: return _hub.GpuFanPercent() is double f2 ? f2.ToString("0", C) + " %" : null;
            case OsdStat.VramTotal: return _hub.Find(SensorRole.VramTotal)?.Value is float vt ? (vt / 1024).ToString("0.0", C) + " GB" : null;
            case OsdStat.RamClock: return RamInfo.ClockMts is int mt ? mt + " MT/s" : null;
            case OsdStat.Fan:
                var rpm = _hub.Find(SensorRole.GpuFanRpm)?.Value; var pct = rpm is float ? null : _hub.GpuFanPercent();   // RPM varsa yüzde gösterilmez
                return rpm is float r ? $"{r:0} RPM" + (pct is double p ? $" ({p:0} %)" : "") : pct is double p2 ? $"{p2:0} %" : null;
            case OsdStat.Time: return DateTime.Now.ToString("HH:mm:ss", C);   // 24 saat, saniyeli
            case OsdStat.CpuTemp: return V(SensorRole.CpuTemp, "0", " °C");
            case OsdStat.CpuPower: return _hub.CpuPower() is float pw ? pw.ToString("0", C) + " W" : null;   // 0 W = okunamıyor
            case OsdStat.CpuUsage: return V(SensorRole.CpuUsage, "0", " %");
            case OsdStat.CpuFreq: return _hub.CpuFrequency() is float hz ? $"{hz:0} MHz" : null;
            case OsdStat.CpuCores:
                var cores = _hub.Sensors.Where(x => x.Kind == "Load" && x.Name.StartsWith("CPU Core #") && x.Value.HasValue)
                    .OrderBy(x => int.TryParse(x.Name.AsSpan(10).ToString().Split(' ')[0], out var n) ? n : 0).Select(x => x.Value!.Value.ToString("0", C)).ToList();
                return cores.Count == 0 ? null : string.Join(" ", cores);
            case OsdStat.Ram:
                if (_hub.Find(SensorRole.RamUsed)?.Value is not float used) return null;
                return _hub.Find(SensorRole.RamAvailable)?.Value is float av ? $"{used:0.0} / {used + av:0.0} GB" : $"{used:0.0} GB";
        }
        return null;
    }
}

/// <summary>Yalnızca düzen editöründe, oyun yokken kullanılır; ekranda "örnek" olarak belirtilir.</summary>
public sealed class SampleOsdValues : IOsdValues
{
    public string ApiName() => "D3D12";
    public float[]? Frametimes() { var a = new float[90]; for (int i = 0; i < a.Length; i++) a[i] = (float)(6.9 + 0.8 * Math.Sin(i * 0.7)) + (i % 31 == 0 ? 9f : 0f); a[^1] = 33.3f; return a; }
    public (string Num, string Unit)? Compact(OsdStat s) => s switch
    {
        OsdStat.Fps => ("144", "FPS"), OsdStat.AvgFps => ("141", Loc.Lang == "tr" ? "ORT" : "AVG"), OsdStat.Low1 => ("112", Loc.Lang == "tr" ? "%1L" : "1%L"), OsdStat.Low01 => ("96", Loc.Lang == "tr" ? "%0,1L" : "0.1%L"), OsdStat.Frametime => ("6.9", "ms"),
        OsdStat.GpuTemp => ("67", "°C"), OsdStat.GpuJunction => ("84", "°C"), OsdStat.GpuMemTemp => ("72", "°C"), OsdStat.GpuUsage => ("98", "%"), OsdStat.GpuClock => ("2480", "MHz"),
        OsdStat.GpuMemClock => ("2000", "MHz"), OsdStat.GpuVoltage => ("1.125", "V"), OsdStat.GpuPower => ("186.0", "W"), OsdStat.Vram => ("7410", "MB"), OsdStat.Fan => ("1450", "RPM"),
        OsdStat.MemController => ("61", "%"), OsdStat.CpuTemp => ("62", "°C"), OsdStat.CpuUsage => ("34", "%"), OsdStat.CpuFreq => ("4650", "MHz"), OsdStat.CpuPower => ("78.0", "W"), OsdStat.Ram => ("14200", "MB"),
        _ => null
    };
    public string? Get(OsdStat s) => s switch
    {
        OsdStat.Fps => "144", OsdStat.AvgFps => "141", OsdStat.Low1 => "112", OsdStat.Low01 => "96", OsdStat.Frametime => "6.9 ms",
        OsdStat.GpuTemp => "67 °C", OsdStat.GpuJunction => "84 °C", OsdStat.GpuMemTemp => "72 °C", OsdStat.GpuUsage => "98 %",
        OsdStat.GpuClock => "2480 MHz", OsdStat.GpuMemClock => "2000 MHz", OsdStat.GpuVoltage => "1.125 V", OsdStat.GpuPower => "186 W",
        OsdStat.Vram => "7.4 / 12.0 GB", OsdStat.Fan => "1450 RPM (48 %)", OsdStat.MemController => "61 %",
        OsdStat.CpuTemp => "62 °C", OsdStat.CpuUsage => "34 %", OsdStat.CpuCores => "41 28 33 30 52 19 25 36", OsdStat.CpuFreq => "4650 MHz",
        OsdStat.Ram => "14.2 / 32.0 GB", OsdStat.CpuPower => "78 W", OsdStat.FanPercent => "48 %", OsdStat.VramTotal => "12.0 GB", OsdStat.RamClock => "6000 MT/s", OsdStat.Time => "21:45:08", _ => null
    };
}

public static class OsdLabels
{
    static readonly Dictionary<OsdStat, (string Tr, string En)> L = new()
    {
        [OsdStat.Fps] = ("FPS", "FPS"), [OsdStat.AvgFps] = ("Ort. FPS", "Avg FPS"), [OsdStat.Low1] = ("%1 Low", "1% Low"),
        [OsdStat.Low01] = ("%0,1 Low", "0.1% Low"), [OsdStat.Frametime] = ("Kare süresi", "Frametime"),
        [OsdStat.GpuTemp] = ("GPU Sıc.", "GPU Temp"), [OsdStat.GpuJunction] = ("GPU Junction", "GPU Junction"),
        [OsdStat.GpuMemTemp] = ("GPU Bellek Sıc.", "GPU Mem Temp"), [OsdStat.GpuUsage] = ("GPU Kullanım", "GPU Usage"),
        [OsdStat.GpuClock] = ("GPU Saat", "GPU Clock"), [OsdStat.GpuMemClock] = ("Bellek Saat", "Mem Clock"),
        [OsdStat.GpuVoltage] = ("GPU Voltaj", "GPU Voltage"), [OsdStat.GpuPower] = ("GPU Güç", "GPU Power"),
        [OsdStat.Vram] = ("VRAM", "VRAM"), [OsdStat.Fan] = ("Fan", "Fan"), [OsdStat.MemController] = ("Bellek Denetleyici", "Mem Controller"),
        [OsdStat.CpuTemp] = ("CPU Sıc.", "CPU Temp"), [OsdStat.CpuUsage] = ("CPU Kullanım", "CPU Usage"),
        [OsdStat.CpuCores] = ("CPU Çekirdekler", "CPU Cores"), [OsdStat.CpuFreq] = ("CPU Frekans", "CPU Freq"), [OsdStat.Ram] = ("RAM", "RAM"), [OsdStat.CpuPower] = ("CPU Güç", "CPU Power"), [OsdStat.Time] = ("Saat", "Time"), [OsdStat.FrametimeGraph] = ("Kare süresi grafiği", "Frametime graph")
        ,[OsdStat.FanPercent] = ("Fan %", "Fan %"), [OsdStat.VramTotal] = ("VRAM Toplam", "VRAM Total"), [OsdStat.RamClock] = ("RAM Saat", "RAM Clock")
    };
    public static string Of(OsdStat s, string lang) => lang == "tr" ? L[s].Tr : L[s].En;
}
