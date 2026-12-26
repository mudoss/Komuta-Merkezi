using System.Diagnostics;

namespace GpuKontrol.Monitoring;

/// <summary>
/// Sensör sürücüsü (PawnIO) yokken CPU saati: Görev Yöneticisi gibi, temel frekans x "% Processor Performance".
/// Sayaçlar ilk kullanımda arka planda açılır (yaklaşık yarım saniye sürer); hazır olana kadar null döner.
/// </summary>
internal static class CpuClock
{
    static PerformanceCounter? _perf, _freq; static int _state;   // 0: başlamadı, 1: açılıyor, 2: hazır, 3: kullanılamıyor

    public static float? Read()
    {
        if (Volatile.Read(ref _state) == 0 && Interlocked.CompareExchange(ref _state, 1, 0) == 0) Task.Run(Init);
        if (Volatile.Read(ref _state) != 2) return null;
        try
        {
            float perf = _perf!.NextValue(), baseMhz = _freq!.NextValue();
            return perf > 0 && baseMhz > 0 ? baseMhz * perf / 100f : null;
        }
        catch { return null; }
    }

    static void Init()
    {
        try
        {
            _perf = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
            _freq = new PerformanceCounter("Processor Information", "Processor Frequency", "_Total", true);
            _perf.NextValue(); _freq.NextValue();
            Volatile.Write(ref _state, 2);
        }
        catch (Exception e) { App.Log.Warn("CPU saat sayaçları açılamadı: " + e.Message); Volatile.Write(ref _state, 3); }
    }
}
