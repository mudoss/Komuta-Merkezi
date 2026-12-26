namespace GpuKontrol.Core;

public readonly record struct FrameSnapshot(
    bool Active, double Fps, double AvgFps, double Low1, double Low01, double FrametimeMs, int SampleCount);

/// <summary>
/// native/common/shared.h ile aynı düzen: sürüm, sınırlayıcı, OSD anahtarı ve gerçek kare süresi halkası.
/// FPS istatistikleri yalnızca oyundan gelen gerçek kare sürelerinden hesaplanır.
/// </summary>
internal sealed unsafe class GameLink : IDisposable
{
    const int Capacity = 2048, OffLimiter = 4, OffLimit = 8, OffOsd = 12, OffPid = 16, OffHead = 20, OffApi = 24, OffFrames = 28, OffHeartbeat = OffFrames + Capacity * 4;
    const int OffExcluded = OffHeartbeat + 4, ExcludeChars = 1024;
    const int OffFlatPacing = OffExcluded + ExcludeChars * 2;
    readonly SharedBlock _block = SharedBlock.Create(@"Local\GpuKontrol.Shared.v1", OffFlatPacing + 4);
    readonly Timer _heartbeat;
    readonly float[] _recent = new float[Capacity], _sorted = new float[Capacity];
    int _lastHead; long _lastChange; int _recentCount;
    FrameSnapshot _held; int _heldPid; long _aliveAt; bool _alive;      // alt-tab: oyun kare üretmese de son değerler tutulur
    // Ortak anlık görüntü: OSD, önizleme ve izleme aynı sonucu kullanır; farklı iş parçacıkları tamponları karıştırmaz.
    const int SnapshotMs = 50;
    readonly object _gate = new(); FrameSnapshot _snapshot; long _snapshotAt = long.MinValue / 2;

    public GameLink()
    {
        *(uint*)_block.Ptr = 1;
        Beat();
        // Arayüzden bağımsız iş parçacığı: pencere meşgulken de sürer; uygulama çökünce durur.
        _heartbeat = new Timer(_ => Beat(), null, 500, 500);
    }
    void Beat() => Set(OffHeartbeat, Environment.TickCount);

    /// <summary>Hariç tutulan program adlarını oyun tarafına yazar. Sığmıyorsa false (hiçbir şey değişmez).</summary>
    public bool SetExcluded(IReadOnlyCollection<string> names)
    {
        string text = names.Count == 0 ? "" : "|" + string.Join("|", names) + "|";
        if (text.Length >= ExcludeChars) return false;
        var dst = new Span<char>(_block.Ptr + OffExcluded, ExcludeChars);
        dst.Clear(); text.AsSpan().CopyTo(dst);
        return true;
    }

    public bool LimiterOn { get => Get(OffLimiter) != 0; set => Set(OffLimiter, value ? 1 : 0); }
    /// <summary>0 = sınırsız. Değer FPS cinsindendir; ortak bellekte FPS*1000 saklanır.</summary>
    /// <summary>false: düşük gecikme (varsayılan); true: düz frametime.</summary>
    public bool FlatPacing { get => Get(OffFlatPacing) != 0; set => Set(OffFlatPacing, value ? 1 : 0); }
    public double FpsLimit { get => Get(OffLimit) / 1000.0; set => Set(OffLimit, (int)Math.Round(Math.Max(0, value) * 1000)); }
    public bool OsdOn { get => Get(OffOsd) != 0; set => Set(OffOsd, value ? 1 : 0); }
    public int ActivePid => Get(OffPid);
    /// <summary>Oyunun grafik API'si: 9/10/11/12 = Direct3D, 20 = OpenGL, 30 = Vulkan, 0 = bilinmiyor.</summary>
    public string ApiName => Get(OffApi) switch { 9 => "D3D9", 10 => "D3D10", 11 => "D3D11", 12 => "D3D12", 20 => "OPENGL", 30 => "VULKAN", _ => "FPS" };

    int Get(int off) => Volatile.Read(ref *(int*)(_block.Ptr + off));
    void Set(int off, int v) => Volatile.Write(ref *(int*)(_block.Ptr + off), v);

    /// <summary>Son kare sürelerini (ms, eskiden yeniye) verir. Çizim için.</summary>
    public int CopyRecent(float[] dst)
    {
        int head = Get(OffHead), n = Math.Min(Math.Min(head, Capacity), dst.Length);
        var f = (float*)(_block.Ptr + OffFrames);
        for (int i = 0; i < n; i++) dst[i] = f[(uint)(head - n + i) % Capacity];
        return n;
    }

    public FrameSnapshot Read()
    {
        lock (_gate)
        {
            long now = Environment.TickCount64;
            if (now - _snapshotAt >= SnapshotMs) { _snapshot = Compute(); _snapshotAt = now; }
            return _snapshot;
        }
    }

    /// <summary>Anlık görüntüdeki kare sürelerinin kopyası (eskiden yeniye); 2'den az kare varsa null.</summary>
    public float[]? Frames()
    {
        lock (_gate) return Read().Active && _recentCount >= 2 ? _recent.AsSpan(0, _recentCount).ToArray() : null;
    }

    FrameSnapshot Compute()
    {
        int head = Get(OffHead);
        if (head != _lastHead) { _lastHead = head; _lastChange = Environment.TickCount64; }
        int n = CopyRecent(_recent);
        _recentCount = n;
        // 1,5 sn yeni kare gelmediyse oyun yok sayılır.
        if (n < 2 || Environment.TickCount64 - _lastChange > 1500)
        {
            // Oyun öne gelmediği için kare üretmiyor olabilir (alt-tab, küçültme). İşlem yaşadıkça son değerler kalır.
            if (_held.Active && StillRunning(_heldPid)) return _held;
            _held = default; return default;
        }

        double total = 0;
        for (int i = 0; i < n; i++) total += _recent[i];
        double acc = 0; int cnt = 0;
        for (int i = n - 1; i >= 0 && acc < 1000; i--) { acc += _recent[i]; cnt++; }

        Array.Copy(_recent, _sorted, n);
        Array.Sort(_sorted, 0, n);                       // artan: en kötü kareler sonda
        double Low(double share)
        {
            int k = Math.Max(1, (int)(n * share)); double sum = 0;
            for (int i = n - k; i < n; i++) sum += _sorted[i];
            return 1000.0 / (sum / k);
        }
        _held = new FrameSnapshot(true, cnt * 1000.0 / acc, n * 1000.0 / total, Low(0.01), Low(0.001), _recent[n - 1], n);
        _heldPid = ActivePid;
        return _held;
    }

    bool StillRunning(int pid)
    {
        if (pid <= 0) return false;
        long now = Environment.TickCount64;
        if (now - _aliveAt < 1000) return _alive;
        _aliveAt = now;
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); _alive = !p.HasExited; } catch { _alive = false; }
        return _alive;
    }

    public void Dispose()
    {
        using (var done = new ManualResetEvent(false))   // bellek bırakılmadan önce son vuruş bitsin
            if (_heartbeat.Dispose(done)) done.WaitOne(1000);
        _block.Dispose();
    }
}
