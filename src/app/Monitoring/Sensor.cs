namespace GpuKontrol.Monitoring;

public enum SensorRole
{
    None, GpuEdgeTemp, GpuJunctionTemp, GpuMemoryTemp, GpuUsage, GpuCoreClock, GpuMemoryClock, GpuVoltage,
    GpuPower, GpuFanRpm, GpuFanPercent, GpuMemoryControllerUsage, GpuVideoEngineUsage, VramUsed, VramTotal,
    CpuTemp, CpuUsage, CpuFrequency, CpuPower, RamUsed, RamAvailable, RamUsage
}

/// <summary>Donanımın bildirdiği her sensör dinamik olarak bir Sensor olur; sabit liste yoktur.</summary>
public sealed class Sensor
{
    public const int MaxHistory = 7200;
    public required string Id { get; init; }
    public required string Hardware { get; init; }
    public required string Name { get; init; }
    public required string Unit { get; init; }
    public required string Kind { get; init; }        // Temperature, Load, Clock, ...
    public SensorRole Role { get; set; }
    public bool Visible { get; set; } = true;
    public float? Value { get; private set; }
    public float Min { get; private set; } = float.MaxValue;
    public float Max { get; private set; } = float.MinValue;
    public double Average => _count == 0 ? 0 : _sum / _count;
    public List<(long Ms, float Value)> History { get; } = new();
    double _sum; long _count;

    public string DisplayName => $"{Hardware} · {Name}";

    internal void Push(long ms, float? v)
    {
        Value = v;
        if (v is not float f || float.IsNaN(f)) return;
        Min = Math.Min(Min, f); Max = Math.Max(Max, f); _sum += f; _count++;
        lock (History) { History.Add((ms, f)); if (History.Count > MaxHistory) History.RemoveRange(0, History.Count - MaxHistory); }
    }

    public void ResetStats() { Min = float.MaxValue; Max = float.MinValue; _sum = 0; _count = 0; lock (History) History.Clear(); }
}
