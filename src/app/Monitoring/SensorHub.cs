using System.Globalization;
using System.Text;
using LibreHardwareMonitor.Hardware;

namespace GpuKontrol.Monitoring;

/// <summary>CPU, GPU ve bellek sensörlerini okur. Okunamayan sensör uydurulmaz; listede yer almaz.</summary>
public sealed class SensorHub : IDisposable
{
    readonly Computer _pc = new() { IsGpuEnabled = true };      // CPU ve bellek açılışta sırayla eklenir
    readonly Dictionary<string, Sensor> _sensors = new();
    readonly object _gate = new();
    Timer? _timer;
    int _interval = 1000;

    public event Action? Updated;
    volatile List<Sensor> _snapshot = new();
    /// <summary>Kilitsiz anlık liste: donanım okunurken arayüz beklemez.</summary>
    public IReadOnlyList<Sensor> Sensors => _snapshot;
    public string? OpenError { get; private set; }

    public int IntervalMs
    {
        get => _interval;
        set { _interval = Math.Clamp(value, 250, 10000); _timer?.Change(_interval, _interval); }
    }

    public void Start()
    {
        // Donanımı açmak birkaç saniye sürebilir: pencereyi bekletmemek için arka planda
        Task.Run(() =>
        {
            try { _pc.Open(); } catch (Exception e) { OpenError = e.Message; App.Log.Error("Donanım açılamadı", e); }
            Tick();                                  // önce ekran kartı: en hızlı hazır olan
            Add(() => _pc.IsCpuEnabled = true);
            Add(() => _pc.IsMemoryEnabled = true);   // bellek taraması en yavaşı, en sona
            _timer = new Timer(_ => Tick(), null, _interval, _interval);
        });
    }

    void Add(Action enable)
    {
        try { lock (_gate) enable(); } catch (Exception e) { App.Log.Error("Donanım grubu açılamadı", e); }
        Tick();
    }

    void Tick()
    {
        if (!Monitor.TryEnter(_gate)) return;
        try
        {
            long ms = Environment.TickCount64;
            foreach (var hw in _pc.Hardware) Visit(hw, ms);
            _snapshot = _sensors.Values.ToList();
        }
        catch (Exception e) { App.Log.Error("Sensör okuma hatası", e); }
        finally { Monitor.Exit(_gate); }
        Updated?.Invoke();
    }

    void Visit(IHardware hw, long ms)
    {
        hw.Update();
        // Görev Yöneticisi "Kullanımda" değeri değiştirilmiş (diske yazılmayı bekleyen) sayfaları saymaz;
        // LHM (toplam - boş) sayar. Fark kullanılandan düşülüp kullanılabilire eklenir, toplam değişmez.
        float modified = 0, total = 0;
        if (hw.HardwareType == HardwareType.Memory && hw.Identifier.ToString() == "/ram")
        {
            total = hw.Sensors.Where(x => x.SensorType == SensorType.Data).Sum(x => x.Value ?? 0);
            modified = RamInfo.ModifiedGb();
        }
        foreach (var s in hw.Sensors)
        {
            string id = s.Identifier.ToString();
            if (!_sensors.TryGetValue(id, out var sensor))
                _sensors[id] = sensor = new Sensor
                {
                    Id = id, Hardware = hw.Name, Name = s.Name, Kind = s.SensorType.ToString(),
                    Unit = UnitOf(s.SensorType), Role = RoleOf(hw, s)
                };
            float? value = s.Value;
            if (modified > 0 && total > 0) value = sensor.Role switch
            {
                SensorRole.RamUsed => value - modified,
                SensorRole.RamAvailable => value + modified,
                SensorRole.RamUsage => value - 100f * modified / total,
                _ => value
            };
            sensor.Push(ms, value);
        }
        foreach (var sub in hw.SubHardware) Visit(sub, ms);
    }

    static string UnitOf(SensorType t) => t switch
    {
        SensorType.Temperature => "°C", SensorType.Load or SensorType.Control or SensorType.Level => "%",
        SensorType.Clock => "MHz", SensorType.Voltage => "V", SensorType.Power => "W", SensorType.Fan => "RPM",
        SensorType.Data => "GB", SensorType.SmallData => "MB", SensorType.Throughput => "B/s", SensorType.Factor => "x",
        _ => ""
    };

    // Edge ve Junction her zaman ayrı sensörlerdir; ad eşleşmesi sürücünün bildirdiği adlara dayanır.
    static SensorRole RoleOf(IHardware hardware, ISensor s)
    {
        HardwareType hw = hardware.HardwareType;
        // LHM "Virtual Memory" (/vram: RAM + sayfa dosyası) ile fiziksel "Total Memory" (/ram) aynı sensör adlarını
        // kullanır. RAM değerleri yalnızca fiziksel bellekten alınır (Görev Yöneticisi ile aynı).
        if (hw == HardwareType.Memory && hardware.Identifier.ToString() != "/ram") return SensorRole.None;
        string n = s.Name.ToLowerInvariant();
        bool gpu = hw is HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel;
        if (gpu) return s.SensorType switch
        {
            SensorType.Temperature when n.Contains("hot spot") || n.Contains("hotspot") || n.Contains("junction") && !n.Contains("memory") => SensorRole.GpuJunctionTemp,
            SensorType.Temperature when n.Contains("memory") => SensorRole.GpuMemoryTemp,
            SensorType.Temperature when n == "gpu core" || n.Contains("edge") => SensorRole.GpuEdgeTemp,
            SensorType.Load when n == "gpu core" => SensorRole.GpuUsage,
            SensorType.Load when n.Contains("memory controller") => SensorRole.GpuMemoryControllerUsage,
            SensorType.Load when n.Contains("video") => SensorRole.GpuVideoEngineUsage,
            SensorType.Clock when n == "gpu core" => SensorRole.GpuCoreClock,
            SensorType.Clock when n == "gpu memory" => SensorRole.GpuMemoryClock,
            SensorType.Voltage when n.Contains("core") || n == "gpu voltage" => SensorRole.GpuVoltage,
            SensorType.Power when n.Contains("package") || n.Contains("core") || n == "gpu power" => SensorRole.GpuPower,
            SensorType.Fan => SensorRole.GpuFanRpm,
            SensorType.Control when n.Contains("fan") => SensorRole.GpuFanPercent,
            SensorType.SmallData when n == "gpu memory used" => SensorRole.VramUsed,
            SensorType.SmallData when n == "gpu memory total" => SensorRole.VramTotal,
            _ => SensorRole.None
        };
        return (hw, s.SensorType) switch
        {
            (HardwareType.Cpu, SensorType.Temperature) when n.Contains("package") || n.Contains("tctl") || n.Contains("core (tctl") => SensorRole.CpuTemp,
            (HardwareType.Cpu, SensorType.Load) when n == "cpu total" => SensorRole.CpuUsage,
            (HardwareType.Cpu, SensorType.Power) when n.Contains("package") => SensorRole.CpuPower,
            (HardwareType.Memory, SensorType.Load) when n == "memory" => SensorRole.RamUsage,
            (HardwareType.Memory, SensorType.Data) when n == "memory used" => SensorRole.RamUsed,
            (HardwareType.Memory, SensorType.Data) when n == "memory available" => SensorRole.RamAvailable,
            _ => SensorRole.None
        };
    }

    /// <summary>GPU fanının yüzde hızı: sensör varsa sensör, yoksa yazılımsal eğrinin şu an yazdığı değer (gerçek komut), o da yoksa null.</summary>
    public double? GpuFanPercent() => Find(SensorRole.GpuFanPercent)?.Value is float f ? f : App.Gpu.SoftwareFanPercent;

    public Sensor? Find(SensorRole role) => Sensors.FirstOrDefault(s => s.Role == role && s.Value.HasValue);

    /// <summary>İşlemci frekansı: çekirdek saatlerinin ortalaması.</summary>
    public float? CpuFrequency()
    {
        var c = Sensors.Where(s => s.Kind == "Clock" && s.Hardware.Length > 0 && s.Name.StartsWith("CPU Core #") && s.Value.HasValue).ToList();
        return c.Count == 0 ? CpuClock.Read() : c.Average(s => s.Value!.Value);
    }

    /// <summary>CPU paket gücü: önce sensör sürücüsü, okuyamazsa Windows "Energy Meter" sayacı. İkisi de yoksa null.</summary>
    public float? CpuPower() => Find(SensorRole.CpuPower)?.Value is float w && w > 0.5f ? w : EnergyMeter.Read();

    public void ExportCsv(string path, IEnumerable<Sensor>? selection = null)
    {
        var list = (selection ?? Sensors.Where(s => s.Visible)).ToList();
        var rows = new SortedDictionary<long, float?[]>();
        for (int i = 0; i < list.Count; i++)
            lock (list[i].History)
                foreach (var (ms, v) in list[i].History)
                {
                    if (!rows.TryGetValue(ms, out var r)) rows[ms] = r = new float?[list.Count];
                    r[i] = v;
                }
        var sb = new StringBuilder("Zaman (ms);");
        sb.AppendLine(string.Join(';', list.Select(s => $"\"{s.DisplayName} [{s.Unit}]\"")));
        foreach (var (ms, vals) in rows)
            sb.Append(ms.ToString(CultureInfo.InvariantCulture)).Append(';')
              .AppendLine(string.Join(';', vals.Select(v => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "")));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public void Dispose() { _timer?.Dispose(); try { _pc.Close(); } catch { } }
}
