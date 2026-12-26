using System.Globalization;
using System.Text;
using System.Windows.Threading;
using GpuKontrol.Core;
using GpuKontrol.Osd;

namespace GpuKontrol.Monitoring;

/// <summary>
/// İzleme sekmesinin verisi: OSD istatistikleri için sayısal değer, min/ort/maks ve geçmiş (CSV için).
/// UI iş parçacığında çalışır (GameLink.Read iş parçacığı güvenli değildir).
/// </summary>
public sealed class MonitorStats
{
    public static readonly OsdStat[] Tracked = Enum.GetValues<OsdStat>().Where(s => s != OsdStat.Time && s != OsdStat.CpuCores && s != OsdStat.FrametimeGraph).ToArray();

    public sealed class Series
    {
        public required OsdStat Stat { get; init; }
        public required string Unit { get; init; }
        public double? Value { get; internal set; }
        public double Min { get; internal set; } = double.MaxValue;
        public double Max { get; internal set; } = double.MinValue;
        public double Average => Count == 0 ? 0 : Sum / Count;
        internal double Sum; internal long Count;
        internal readonly List<float> Recent = new();
        public bool HasData => Count > 0;
        public float[] Last(int n) { lock (Recent) return Recent.TakeLast(n).ToArray(); }
    }

    readonly SensorHub _hub; readonly GameLink _link;
    readonly Dictionary<OsdStat, Series> _series = new();
    readonly List<(long Ms, double?[] V)> _rows = new();
    readonly DispatcherTimer _timer = new();
    const int MaxRows = 3600;

    internal MonitorStats(SensorHub hub, GameLink link)
    {
        _hub = hub; _link = link;
        foreach (var s in Tracked) _series[s] = new Series { Stat = s, Unit = UnitOf(s) };
        _timer.Tick += (_, _) => Sample(); Restart();
        // İlk değerler örnekleme aralığı beklenmeden gösterilir
        var ui = Dispatcher.CurrentDispatcher; int first = 3;
        _hub.Updated += () => { if (Interlocked.Decrement(ref first) >= 0) ui.BeginInvoke(new Action(Sample)); };
    }

    public Series Get(OsdStat s) => _series[s];
    public void Restart() { _timer.Stop(); _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(250, App.Settings.SensorIntervalMs)); _timer.Start(); }

    public static string UnitOf(OsdStat s) => s switch
    {
        OsdStat.Fps or OsdStat.AvgFps or OsdStat.Low1 or OsdStat.Low01 => "FPS", OsdStat.Frametime => "ms",
        OsdStat.GpuTemp or OsdStat.GpuJunction or OsdStat.GpuMemTemp or OsdStat.CpuTemp => "°C",
        OsdStat.GpuUsage or OsdStat.MemController or OsdStat.CpuUsage or OsdStat.FanPercent => "%", OsdStat.RamClock => "MT/s", OsdStat.VramTotal => "GB", OsdStat.GpuClock or OsdStat.GpuMemClock or OsdStat.CpuFreq => "MHz",
        OsdStat.GpuVoltage => "V", OsdStat.GpuPower or OsdStat.CpuPower => "W", OsdStat.Vram or OsdStat.Ram => "GB", OsdStat.Fan => "RPM", _ => ""
    };
    public static string Format(OsdStat s, double v) => s switch
    {
        OsdStat.GpuVoltage => v.ToString("0.000", CultureInfo.InvariantCulture), OsdStat.Vram or OsdStat.VramTotal or OsdStat.Ram or OsdStat.Frametime => v.ToString("0.0", CultureInfo.InvariantCulture),
        _ => v.ToString("0", CultureInfo.InvariantCulture)
    };

    double? V(Monitoring.SensorRole r) => _hub.Find(r)?.Value is float f ? f : null;
    double? Read(OsdStat s, FrameSnapshot f) => s switch
    {
        OsdStat.Fps => f.Active ? f.Fps : null, OsdStat.AvgFps => f.Active ? f.AvgFps : null, OsdStat.Low1 => f.Active ? f.Low1 : null,
        OsdStat.Low01 => f.Active ? f.Low01 : null, OsdStat.Frametime => f.Active ? f.FrametimeMs : null,
        OsdStat.GpuTemp => V(SensorRole.GpuEdgeTemp), OsdStat.GpuJunction => V(SensorRole.GpuJunctionTemp), OsdStat.GpuMemTemp => V(SensorRole.GpuMemoryTemp),
        OsdStat.GpuUsage => V(SensorRole.GpuUsage), OsdStat.GpuClock => V(SensorRole.GpuCoreClock), OsdStat.GpuMemClock => V(SensorRole.GpuMemoryClock),
        OsdStat.GpuVoltage => V(SensorRole.GpuVoltage), OsdStat.GpuPower => V(SensorRole.GpuPower), OsdStat.MemController => V(SensorRole.GpuMemoryControllerUsage),
        OsdStat.Vram => V(SensorRole.VramUsed) / 1024, OsdStat.Fan => V(SensorRole.GpuFanRpm),
        OsdStat.CpuTemp => V(SensorRole.CpuTemp), OsdStat.CpuUsage => V(SensorRole.CpuUsage), OsdStat.CpuPower => _hub.CpuPower(), OsdStat.FanPercent => _hub.GpuFanPercent(),
        OsdStat.VramTotal => V(SensorRole.VramTotal) / 1024, OsdStat.RamClock => RamInfo.ClockMts,
        OsdStat.CpuFreq => _hub.CpuFrequency(), OsdStat.Ram => V(SensorRole.RamUsed), _ => null
    };

    void Sample()
    {
        try
        {
            var f = _link.Read(); var row = new double?[Tracked.Length];
            for (int i = 0; i < Tracked.Length; i++)
            {
                var s = _series[Tracked[i]]; double? v = Read(Tracked[i], f); s.Value = v; row[i] = v;
                if (v is double x)
                {
                    s.Min = Math.Min(s.Min, x); s.Max = Math.Max(s.Max, x); s.Sum += x; s.Count++;
                    lock (s.Recent) { s.Recent.Add((float)x); if (s.Recent.Count > MaxRows) s.Recent.RemoveRange(0, s.Recent.Count - MaxRows); }
                }
            }
            _rows.Add((Environment.TickCount64, row)); if (_rows.Count > MaxRows) _rows.RemoveRange(0, _rows.Count - MaxRows);
        }
        catch (Exception e) { App.Log.Error("İzleme örneklemesi", e); }
    }

    public void ResetStats()
    {
        foreach (var s in _series.Values) { s.Min = double.MaxValue; s.Max = double.MinValue; s.Sum = 0; s.Count = 0; lock (s.Recent) s.Recent.Clear(); }
        _rows.Clear();
    }

    public void ExportCsv(string path, IEnumerable<OsdStat> stats, string lang)
    {
        var list = stats.Where(Tracked.Contains).ToList(); var idx = list.Select(s => Array.IndexOf(Tracked, s)).ToList();
        var sb = new StringBuilder("Zaman (ms);");
        sb.AppendLine(string.Join(';', list.Select(s => $"\"{OsdLabels.Of(s, lang)} [{UnitOf(s)}]\"")));
        foreach (var (ms, v) in _rows)
            sb.Append(ms.ToString(CultureInfo.InvariantCulture)).Append(';').AppendLine(string.Join(';', idx.Select(i => v[i]?.ToString("0.###", CultureInfo.InvariantCulture) ?? "")));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }
}
