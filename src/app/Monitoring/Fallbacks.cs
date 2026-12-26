using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GpuKontrol.Monitoring;

/// <summary>Windows "Energy Meter" performans sayacından CPU paket gücü (mW). Her sistemde bulunmaz.</summary>
internal static class EnergyMeter
{
    static List<PerformanceCounter>? _pkg; static int _started;

    public static float? Read()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) Task.Run(Init);
        var list = Volatile.Read(ref _pkg);
        if (list == null || list.Count == 0) return null;
        try { float w = list.Sum(c => c.NextValue()) / 1000f; return w > 0.5f && w < 1500 ? w : null; }
        catch { return null; }
    }

    static void Init()
    {
        try
        {
            var names = new PerformanceCounterCategory("Energy Meter").GetInstanceNames();
            var list = names.Where(n => n.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase))
                .Select(n => new PerformanceCounter("Energy Meter", "Power", n, true)).ToList();
            Volatile.Write(ref _pkg, list);
        }
        catch (Exception e) { App.Log.Warn("Energy Meter sayacı yok: " + e.Message); }
    }
}

/// <summary>Yapılandırılmış RAM hızı (SMBIOS tür 17).</summary>
internal static class RamInfo
{
    [DllImport("kernel32.dll")] static extern uint GetSystemFirmwareTable(uint provider, uint id, byte[]? buffer, uint size);
    static readonly Lazy<int?> _clock = new(Read);
    public static int? ClockMts => _clock.Value;

    static readonly Lazy<PerformanceCounter?> _modified = new(() =>
    {
        try { return new PerformanceCounter("Memory", "Modified Page List Bytes", true); }
        catch (Exception e) { App.Log.Warn("Değiştirilmiş bellek sayacı yok: " + e.Message); return null; }
    });

    /// <summary>Değiştirilmiş sayfa listesi (GB). Sayaç okunamazsa 0.</summary>
    public static float ModifiedGb()
    {
        try { return (_modified.Value?.NextValue() ?? 0) / (1024f * 1024 * 1024); }
        catch { return 0; }
    }

    static int? Read()
    {
        const uint RSMB = 0x52534D42;
        uint size = GetSystemFirmwareTable(RSMB, 0, null, 0);
        if (size < 8) return null;
        var d = new byte[size];
        if (GetSystemFirmwareTable(RSMB, 0, d, size) != size) return null;
        int i = 8;
        while (i + 4 <= d.Length)
        {
            int type = d[i], len = d[i + 1];
            if (len < 4 || i + len > d.Length || type == 127) break;
            if (type == 17 && len >= 0x17 && BitConverter.ToUInt16(d, i + 0x0C) != 0)
            {
                int v = len >= 0x22 ? BitConverter.ToUInt16(d, i + 0x20) : 0;
                if (v == 0 || v == 0xFFFF) v = BitConverter.ToUInt16(d, i + 0x15);
                if (v > 0 && v != 0xFFFF) return v;
            }
            i += len;
            while (i + 1 < d.Length && (d[i] != 0 || d[i + 1] != 0)) i++;
            i += 2;
        }
        return null;
    }
}
