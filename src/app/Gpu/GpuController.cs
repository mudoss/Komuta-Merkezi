using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;

namespace GpuKontrol.Gpu;

/// <summary>
/// GPU ayarlarını güvenli akışla uygular:
///   1) doğrula  2) son kararlı ayarı kaydet  3) "beklemede" işaretini yaz + bağımsız bekçiyi başlat
///   4) uygula  5) geri oku + 20 sn izle (sürücü sıfırlaması, GPU yanıtı, sıcaklık)
///   6a) başarılı: yeni ayar "kararlı" olur, işaret silinir   6b) başarısız: önceki kararlı ayar geri yüklenir, profil devre dışı kalır.
/// Not: 20 sn'lik izleme bir stres testi değildir; ağır yükte çıkan kararsızlık, oyunda ortaya çıkabilir.
/// </summary>
public sealed class GpuController
{
    const string TaskName = "GpuKontrol\\Watchdog";
    readonly List<GkCaps> _caps = new();
    readonly SemaphoreSlim _busy = new(1, 1);
    public IReadOnlyList<GkCaps> Caps => _caps;
    public int Count => _caps.Count;
    public string? InitError { get; private set; }
    /// <summary>(edge, junction) °C. Sensör sisteminden bağlanır.</summary>
    public Func<(float? Edge, float? Junction)>? TempProbe { get; set; }
    public float MaxEdgeC { get; set; } = 95;
    public float MaxJunctionC { get; set; } = 108;
    public int VerifySeconds { get; set; } = 20;
    /// <summary>(profil adı, neden)</summary>
    public event Action<string, string>? ProfileFailed;

    public bool Init()
    {
        try
        {
            int n = GpuNative.gk_init();
            if (n <= 0) { InitError = n == 0 ? "Desteklenen GPU bulunamadı" : "AMD (ADLX) veya NVIDIA (NVML) sürücü arayüzü başlatılamadı"; return false; }
            for (int i = 0; i < n; i++) { if (GpuNative.gk_caps(i, out var c) == 0) _caps.Add(c); }
            return _caps.Count > 0;
        }
        catch (DllNotFoundException) { InitError = "GkGpu.dll bulunamadı"; }
        catch (Exception e) { InitError = e.Message; App.Log.Error("GPU başlatma", e); }
        return false;
    }

    /// <summary>Sürücünün şu an bildirdiği fan eğrisi (arayüzde başlangıç değeri için).</summary>
    public unsafe List<FanPoint> CurrentCurve(int gpu)
    {
        var l = new List<FanPoint>();
        if (GpuNative.gk_read(gpu, out var s, 0) == 0) for (int i = 0; i < s.FanCount; i++) if (s.FanSpeed[i] >= 0) l.Add(new FanPoint(s.FanTemp[i], s.FanSpeed[i]));
        return l;
    }
    public (int MinClock, int MaxClock, int Voltage, int Vram, int Power)? DefaultValues(int gpu) =>
        GpuNative.gk_read(gpu, out var s, 1) == 0 ? (s.MinClock, s.MaxClock, s.Voltage, s.VramClock, s.PowerLimit) : null;
    public (int MinClock, int MaxClock, int Voltage, int Vram, int Power)? CurrentValues(int gpu) =>
        GpuNative.gk_read(gpu, out var s, 0) == 0 ? (s.MinClock, s.MaxClock, s.Voltage, s.VramClock, s.PowerLimit) : null;

    // ---------- Yazılımsal fan eğrisi (Afterburner'daki gibi) ----------
    Timer? _fanTimer; GpuProfile? _fanProfile; int _fanFails, _fanWriteFails, _lastSpeed = -1; long _lastFanWrite;

    /// <summary>Yazılımsal fan döngüsü çalışıyorsa son yazılan fan yüzdesi.</summary>
    public int? SoftwareFanPercent => _fanTimer != null && _lastSpeed >= 0 ? _lastSpeed : null;

    static double Interp(List<FanPoint> curve, double t)
    {
        var c = curve.OrderBy(x => x.Temp).ToList();
        if (t <= c[0].Temp) return c[0].Speed;
        for (int i = 1; i < c.Count; i++)
            if (t <= c[i].Temp) { double a = c[i - 1].Temp, b = c[i].Temp, f = b > a ? (t - a) / (b - a) : 1; return c[i - 1].Speed + f * (c[i].Speed - c[i - 1].Speed); }
        return c[^1].Speed;
    }

    /// <summary>Her 5 sn'de GPU (edge) sıcaklığına göre eğriden hız hesaplar ve sabit hız olarak yazar. Yalnızca uygulama açıkken çalışır.</summary>
    public void StartSoftwareFan(GpuProfile p)
    {
        StopSoftwareFan(false);
        if (p.FanMode != FanMode.SoftwareCurve || p.FanCurve.Count < 2 || p.Gpu < 0 || p.Gpu >= Count || _caps[p.Gpu].Fan == 0) return;
        var rec = EnsureRecovery();     // bekçi çalışmıyorsa fan döngüsü başlatılmaz (uygulama çökerse fan otomatiğe dönmeli)
        if (rec != null) { App.Log.Warn("Yazılımsal fan başlatılmadı: " + rec); return; }
        _fanProfile = p; _fanFails = 0; _fanWriteFails = 0; _lastSpeed = -1; _lastFanWrite = 0;
        SafeStore.Update("status.ini", d => { d["softFan"] = "1"; d["softFanGpu"] = p.Gpu.ToString(); });
        _fanTimer = new Timer(_ => FanTick(), null, 0, 5000);
        App.Log.Info($"Yazılımsal fan eğrisi başladı: {p.Name}");
    }

    /// <summary>Döngüyü durdurur; restoreAuto ise sürücünün varsayılan (otomatik) fan eğrisine döner.</summary>
    public void StopSoftwareFan(bool restoreAuto)
    {
        _fanTimer?.Dispose(); _fanTimer = null;
        var p = _fanProfile; _fanProfile = null;
        if (p == null) return;
        if (restoreAuto) RestoreAutoFan(p.Gpu);
        SafeStore.Update("status.ini", d => d["softFan"] = "0");
    }

    /// <summary>Fanı hemen sürücünün otomatik eğrisine döndürür.</summary>
    public void SetAutoFan(int gpu) { StopSoftwareFan(false); RestoreAutoFan(gpu); }

    unsafe void RestoreAutoFan(int gpu)
    {
        try { if (GpuNative.gk_read(gpu, out var d, 1) == 0 && d.FanCount > 0) GpuNative.gk_apply(gpu, ref d, (int)GkMask.FanCurve); }
        catch (Exception e) { App.Log.Error("Fan otomatiğe döndürülemedi", e); }
    }

    /// <summary>Art arda 3 kez yazılamazsa fan son hızında takılı kalmasın: otomatiğe dönülür.</summary>
    void FanWriteFailed()
    {
        App.Log.Warn("Fan hızı ayarlanamadı");
        if (++_fanWriteFails >= 3) { App.Log.Warn("Fan 3 kez ayarlanamadı; otomatiğe döndürülüyor"); StopSoftwareFan(true); }
    }

    unsafe void FanTick()
    {
        var p = _fanProfile; if (p == null) return;
        if (!_busy.Wait(0)) return;                       // ayar uygulanırken/geri alınırken dokunma
        try
        {
            var (edge, _) = TempProbe?.Invoke() ?? ((float?)null, (float?)null);
            if (edge is not float t)
            {
                if (++_fanFails >= 3) { App.Log.Warn("GPU sıcaklığı okunamadı; fan otomatiğe döndürülüyor"); StopSoftwareFan(true); }
                return;
            }
            _fanFails = 0;
            var c = _caps[p.Gpu];
            int target = (int)Math.Round(Math.Clamp(Interp(p.FanCurve, t), c.FanSpeedLo, c.FanSpeedHi));
            bool refresh = Environment.TickCount64 - _lastFanWrite > 60000;
            if (target == _lastSpeed && !refresh) return;
            if (GpuNative.gk_read(p.Gpu, out var st, 0) != 0 || st.FanCount == 0) { FanWriteFailed(); return; }
            for (int i = 0; i < st.FanCount; i++) st.FanSpeed[i] = target;   // tüm noktalar aynı: sabit hız
            if (GpuNative.gk_apply(p.Gpu, ref st, (int)GkMask.FanCurve) == 0) { _lastSpeed = target; _lastFanWrite = Environment.TickCount64; _fanWriteFails = 0; }
            else FanWriteFailed();
        }
        catch (Exception e) { App.Log.Error("Yazılımsal fan", e); FanWriteFailed(); }
        finally { _busy.Release(); }
    }

    /// <summary>Profil, sürücünün şu anki değerleriyle uyuşuyor mu? (null alan = karşılaştırma dışı)</summary>
    public bool Matches(GpuProfile p)
    {
        var cur = CurrentValues(p.Gpu); if (cur == null) return false;
        static bool Eq(int? want, int have) => want == null || Math.Abs(want.Value - have) <= 2;
        return Eq(p.MinClock, cur.Value.MinClock) && Eq(p.MaxClock, cur.Value.MaxClock) && Eq(p.Voltage, cur.Value.Voltage) && Eq(p.VramClock, cur.Value.Vram) && Eq(p.PowerLimit, cur.Value.Power);
    }

    /// <summary>
    /// Windows açılışında uygulanacak profili ayarlar (Afterburner gibi: önceden elle doğrulama gerekmez).
    /// Koruma sürer: açılışta sistem donarsa bir sonraki açılışta güvenli ayar geri yüklenir ve otomatik kapatılır.
    /// Yazılımsal fan modunda açılış dosyasına fan yazılmaz; uygulama açılana kadar sürücünün otomatik fanı çalışır.
    /// </summary>
    const string Unreadable = "Kurtarma dosyası okunamadı; güvenlik için ayar uygulanmadı.";

    public ApplyResult EnableStartup(GpuProfile p)
    {
        if (p.Gpu < 0 || p.Gpu >= Count) return new(false, "GPU bulunamadı");
        var errors = GpuLimits.Validate(p, _caps[p.Gpu]); if (errors.Count > 0) return new(false, string.Join("\n", errors));
        if (!SafeStore.TryRead("status.ini", out _) || !SafeStore.TryRead($"stable{p.Gpu}.ini", out _)) return new(false, Unreadable);
        var rec = EnsureRecovery(); if (rec != null) return new(false, rec);
        var (state, mask, err) = Build(p); if (err != null) return new(false, err);
        if (p.FanMode == FanMode.SoftwareCurve) mask &= ~GkMask.FanCurve;
        if (!File.Exists(Path.Combine(SafeStore.Dir, $"stable{p.Gpu}.ini")) && GpuNative.gk_read(p.Gpu, out var baseline, 0) == 0)
            SafeStore.Write($"stable{p.Gpu}.ini", SafeStore.StateToIni(baseline, FullMask(_caps[p.Gpu], baseline), "baseline"));
        SafeStore.Write($"startup{p.Gpu}.ini", SafeStore.StateToIni(state, mask, p.Name));
        SafeStore.Update("status.ini", d => { d["startupEnabled"] = "1"; d["startupName"] = p.Name; d["pendingGpu"] = p.Gpu.ToString(); });
        return new(true, "Açılış profili ayarlandı");
    }

    public void Shutdown() { try { GpuNative.gk_shutdown(); } catch { } }

    // ---------- Güvenlik altyapısı ----------
    static string WatchdogExe => Path.Combine(AppContext.BaseDirectory, "GkWatchdog.exe");

    /// <summary>Kurtarma bileşenleri hazır değilse ayar uygulanmaz.</summary>
    string? EnsureRecovery()
    {
        if (!File.Exists(WatchdogExe)) return "Kurtarma bileşeni (GkWatchdog.exe) bulunamadı; güvenlik için ayar uygulanmadı.";
        var st = SafeStore.Read("status.ini");
        if (!st.TryGetValue("watchdogPath", out var p) || !string.Equals(p, WatchdogExe, StringComparison.OrdinalIgnoreCase))
        {
            if (!Run("schtasks", $"/Create /F /TN \"{TaskName}\" /SC ONSTART /DELAY 0000:20 /RU SYSTEM /RL HIGHEST /TR \"\\\"{WatchdogExe}\\\" --boot\"", out var o))
                return "Açılış kurtarma görevi oluşturulamadı; güvenlik için ayar uygulanmadı. " + o;
            SafeStore.Update("status.ini", d => d["watchdogPath"] = WatchdogExe);
        }
        try { Process.Start(new ProcessStartInfo(WatchdogExe, $"--guard {Environment.ProcessId}") { CreateNoWindow = true, UseShellExecute = false }); }
        catch (Exception e) { return "Kurtarma bekçisi başlatılamadı: " + e.Message; }
        return null;
    }

    static bool Run(string exe, string args, out string output)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode == 0;
        }
        catch (Exception e) { output = e.Message; return false; }
    }

    static bool DriverResetSince(DateTime utc)
    {
        try
        {
            string q = $"*[System[Provider[@Name='Display'] and (EventID=4101) and TimeCreated[@SystemTime>='{utc:yyyy-MM-ddTHH:mm:ss.fffZ}']]]";
            using var r = new EventLogReader(new EventLogQuery("System", PathType.LogName, q));
            return r.ReadEvent() != null;
        }
        catch { return false; }
    }

    // ---------- Durum <-> profil ----------

    unsafe (GkState State, GkMask Mask, string? Error) Build(GpuProfile p)
    {
        GkState cur = default, def = default; GkMask mask = GkMask.None;
        if (GpuNative.gk_read(p.Gpu, out cur, 0) != 0) return (cur, mask, "GPU ayarları okunamadı");
        bool haveDef = GpuNative.gk_read(p.Gpu, out def, 1) == 0;
        var s = cur; var c = _caps[p.Gpu];

        // null alan = varsayılana dön (varsayılan okunabiliyorsa). Lambda kullanılmaz: fixed-buffer'lı yerel değişkenler yakalanamaz.
        int? Pick(int? v, int defVal, int supported) => supported == 0 ? null : v ?? (haveDef ? defVal : null);
        if (Pick(p.MinClock, def.MinClock, c.Gfx * (1 - c.Nvidia)) is int a1) { s.MinClock = a1; mask |= GkMask.MinClock; }
        if (Pick(p.MaxClock, def.MaxClock, c.Gfx) is int a2) { s.MaxClock = a2; mask |= GkMask.MaxClock; }
        if (Pick(p.Voltage, def.Voltage, c.Gfx * (1 - c.Nvidia)) is int a3) { s.Voltage = a3; mask |= GkMask.Voltage; }
        if (Pick(p.VramClock, def.VramClock, c.Vram) is int a4) { s.VramClock = a4; mask |= GkMask.VramClock; }
        if (Pick(p.PowerLimit, def.PowerLimit, c.Power) is int a5) { s.PowerLimit = a5; mask |= GkMask.Power; }
        if (c.Temp != 0 && (p.TempLimit ?? (haveDef ? def.TempLimit : 0)) is int t1 && t1 > 0) { s.TempLimit = t1; mask |= GkMask.TempLimit; }
        if (c.Lock != 0) { s.LockClock = p.LockClock ?? 0; mask |= GkMask.LockClock; }
        if (p.ZeroRpm is bool z && c.ZeroRpm != 0) { s.ZeroRpm = z ? 1 : 0; mask |= GkMask.ZeroRpm; }

        if (c.Fan != 0)
        {
            int n = cur.FanCount;
            if (p.FanMode == FanMode.Auto) { if (haveDef && def.FanCount > 0) { s.FanCount = def.FanCount; for (int i = 0; i < def.FanCount; i++) { s.FanTemp[i] = def.FanTemp[i]; s.FanSpeed[i] = def.FanSpeed[i]; } mask |= GkMask.FanCurve; } }
            else if (p.FanMode == FanMode.SoftwareCurve) { /* eğriyi yazılımsal döngü yönetir */ }
            else if (p.FanMode == FanMode.Manual) { for (int i = 0; i < n; i++) { s.FanTemp[i] = cur.FanTemp[i]; s.FanSpeed[i] = p.ManualFanPercent; } s.FanCount = n; mask |= GkMask.FanCurve; }
            else
            {
                // Sürücü sabit sayıda nokta ister; farklı sayıda nokta girildiyse eğri doğrusal olarak uyarlanır.
                var curve = p.FanCurve.Count == n ? p.FanCurve : Resample(p.FanCurve, n);
                if (curve.Count != n) return (s, mask, "Fan eğrisi boş");
                for (int i = 0; i < n; i++) { s.FanTemp[i] = curve[i].Temp; s.FanSpeed[i] = curve[i].Speed; }
                s.FanCount = n; mask |= GkMask.FanCurve;
            }
        }
        return (s, mask, null);
    }

    /// <summary>
    /// Eğriyi sürücünün nokta sayısına uyarlar ve şeklini korur: fazla noktalarda doğrusal enterpolasyondan en az sapan nokta çıkarılır,
    /// eksik noktalarda en geniş aralığın ortasına enterpolasyonlu nokta eklenir.
    /// </summary>
    static List<FanPoint> Resample(List<FanPoint> src, int n)
    {
        var r = src.OrderBy(x => x.Temp).ToList();
        if (r.Count == 0 || n <= 0) return new();
        while (r.Count > n && r.Count > 2)
        {
            int best = 1; double bestErr = double.MaxValue;
            for (int i = 1; i < r.Count - 1; i++)
            {
                double a = r[i - 1].Temp, b = r[i + 1].Temp, f = b > a ? (r[i].Temp - a) / (b - a) : 0;
                double err = Math.Abs(r[i - 1].Speed + f * (r[i + 1].Speed - r[i - 1].Speed) - r[i].Speed);
                if (err < bestErr) { bestErr = err; best = i; }
            }
            r.RemoveAt(best);
        }
        while (r.Count < n)
        {
            if (r.Count == 1) { r.Add(new FanPoint(r[0].Temp + 1, r[0].Speed)); continue; }
            int w = 0; for (int i = 1; i < r.Count; i++) if (r[i].Temp - r[i - 1].Temp > r[w + 1].Temp - r[w].Temp) w = i - 1;
            r.Insert(w + 1, new FanPoint((r[w].Temp + r[w + 1].Temp) / 2, (r[w].Speed + r[w + 1].Speed) / 2));
        }
        return r;
    }

    static unsafe (GkState, GkMask) FromIni(Dictionary<string, string> d)
    {
        GkState s = default; GkMask m = GkMask.None;
        int? G(string k) => d.TryGetValue(k, out var v) && int.TryParse(v, out var i) ? i : null;
        if (G("minClock") is int a) { s.MinClock = a; m |= GkMask.MinClock; }
        if (G("maxClock") is int b) { s.MaxClock = b; m |= GkMask.MaxClock; }
        if (G("voltage") is int v) { s.Voltage = v; m |= GkMask.Voltage; }
        if (G("vramClock") is int r) { s.VramClock = r; m |= GkMask.VramClock; }
        if (G("powerLimit") is int w) { s.PowerLimit = w; m |= GkMask.Power; }
        if (G("tempLimit") is int t) { s.TempLimit = t; m |= GkMask.TempLimit; }
        if (G("lockClock") is int l) { s.LockClock = l; m |= GkMask.LockClock; }
        if (G("zeroRpm") is int z) { s.ZeroRpm = z; m |= GkMask.ZeroRpm; }
        int n = Math.Clamp(G("fanCount") ?? 0, 0, GkState.FanPoints);
        if (n > 0) { s.FanCount = n; for (int i = 0; i < n; i++) { s.FanTemp[i] = G($"fanTemp{i}") ?? 0; s.FanSpeed[i] = G($"fanSpeed{i}") ?? 0; } m |= GkMask.FanCurve; }
        return (s, m);
    }

    static GkMask FullMask(GkCaps c, GkState s) =>
        (c.Gfx != 0 ? (c.Nvidia != 0 ? GkMask.MaxClock : GkMask.MinClock | GkMask.MaxClock | GkMask.Voltage) : 0) | (c.Vram != 0 ? GkMask.VramClock : 0) |
        (c.Power != 0 ? GkMask.Power : 0) | (c.Fan != 0 && s.FanCount > 0 ? GkMask.FanCurve : 0) | (c.ZeroRpm != 0 ? GkMask.ZeroRpm : 0) |
        (c.Temp != 0 && s.TempLimit > 0 ? GkMask.TempLimit : 0) | (c.Lock != 0 ? GkMask.LockClock : 0);

    /// <summary>Son kararlı ayarı (yoksa sürücü varsayılanlarını) geri yükler.</summary>
    void Rollback(int gpu)
    {
        var ini = SafeStore.Read($"stable{gpu}.ini");
        var (s, m) = FromIni(ini);
        if (m == GkMask.None || GpuNative.gk_apply(gpu, ref s, (int)m) != 0) GpuNative.gk_reset(gpu);
    }

    static bool Close(int a, int b) => Math.Abs(a - b) <= 2;
    static unsafe bool ReadBackMatches(GkState want, GkState got, GkMask m, out string field)
    {
        field = "";
        if (m.HasFlag(GkMask.MinClock) && !Close(want.MinClock, got.MinClock)) { field = "çekirdek min saat"; return false; }
        if (m.HasFlag(GkMask.MaxClock) && !Close(want.MaxClock, got.MaxClock)) { field = "çekirdek maks saat"; return false; }
        if (m.HasFlag(GkMask.Voltage) && !Close(want.Voltage, got.Voltage)) { field = "voltaj"; return false; }
        if (m.HasFlag(GkMask.VramClock) && !Close(want.VramClock, got.VramClock)) { field = "bellek saati"; return false; }
        if (m.HasFlag(GkMask.Power) && !Close(want.PowerLimit, got.PowerLimit)) { field = "güç limiti"; return false; }
        if (m.HasFlag(GkMask.TempLimit) && !Close(want.TempLimit, got.TempLimit)) { field = "sıcaklık limiti"; return false; }
        if (m.HasFlag(GkMask.FanCurve))
            for (int i = 0; i < want.FanCount; i++)
                if (i >= got.FanCount || !Close(want.FanSpeed[i], got.FanSpeed[i]) || !Close(want.FanTemp[i], got.FanTemp[i])) { field = "fan eğrisi"; return false; }
        return true;
    }

    // ---------- Genel işlemler ----------
    public async Task<ApplyResult> ApplyAsync(GpuProfile p, CancellationToken ct = default)
    {
        if (p.Gpu < 0 || p.Gpu >= Count) return new(false, "GPU bulunamadı");
        if (p.Disabled) return new(false, "Profil devre dışı: " + (p.DisabledReason ?? "önceki uygulama başarısız oldu"));
        var errors = GpuLimits.Validate(p, _caps[p.Gpu]);
        if (errors.Count > 0) return new(false, string.Join("\n", errors));
        if (!await _busy.WaitAsync(0, ct)) return new(false, "Başka bir ayar uygulanıyor");
        try
        {
            if (!SafeStore.TryRead("status.ini", out var status) || !SafeStore.TryRead($"stable{p.Gpu}.ini", out _))
                return new(false, Unreadable);
            if (status.GetValueOrDefault("pending") == "1") return new(false, "Doğrulanmamış bir ayar bekliyor; önce sıfırlayın");
            var recovery = EnsureRecovery();
            if (recovery != null) return new(false, recovery);

            StopSoftwareFan(false);
            var (state, mask, err) = Build(p);
            if (err != null) return new(false, err);

            // Önceki kararlı ayar: yoksa mevcut durum taban çizgisi olur.
            if (!File.Exists(Path.Combine(SafeStore.Dir, $"stable{p.Gpu}.ini")) && GpuNative.gk_read(p.Gpu, out var baseline, 0) == 0)
                SafeStore.Write($"stable{p.Gpu}.ini", SafeStore.StateToIni(baseline, FullMask(_caps[p.Gpu], baseline), "baseline"));

            if (!SafeStore.Update("status.ini", d => { d["pending"] = "1"; d["pendingGpu"] = p.Gpu.ToString(); d["pendingName"] = p.Name; }))
                return new(false, Unreadable);
            DateTime start = DateTime.UtcNow.AddSeconds(-1);
            App.Log.Info($"Uygulanıyor: {p.Name} (GPU {p.Gpu}, maske {mask})");

            int failed = GpuNative.gk_apply(p.Gpu, ref state, (int)mask);
            if (failed != 0) return Fail(p, $"Sürücü şu ayarları reddetti: {(GkMask)failed}", (GkMask)failed);

            for (int sec = 0; sec < VerifySeconds; sec++)
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
                if (GpuNative.gk_read(p.Gpu, out var got, 0) != 0) return Fail(p, "GPU yanıt vermedi (sürücü sıfırlanmış olabilir)");
                if (sec == 0 && !ReadBackMatches(state, got, mask, out var field)) return Fail(p, $"Sürücü {field} değerini kabul etmedi");
                if (DriverResetSince(start)) return Fail(p, "Ekran sürücüsü sıfırlandı (TDR, olay 4101)");
                var (edge, junc) = TempProbe?.Invoke() ?? ((float?)null, (float?)null);
                if (edge > MaxEdgeC || junc > MaxJunctionC) return Fail(p, $"Sıcaklık sınırı aşıldı (edge {edge:0}°C, junction {junc:0}°C)");
            }

            GpuNative.gk_read(p.Gpu, out var final, 0);
            SafeStore.Write($"stable{p.Gpu}.ini", SafeStore.StateToIni(final, FullMask(_caps[p.Gpu], final), p.Name));
            SafeStore.Update("status.ini", d => d["pending"] = "0");
            App.Log.Info($"Doğrulandı: {p.Name}");
            if (p.FanMode == FanMode.SoftwareCurve) StartSoftwareFan(p);
            return new(true, "Ayarlar uygulandı ve 20 sn izlemede kararlı göründü (stres testi değildir).");
        }
        catch (OperationCanceledException) { Rollback(p.Gpu); SafeStore.Update("status.ini", d => d["pending"] = "0"); return new(false, "İptal edildi; önceki ayar geri yüklendi"); }
        catch (Exception e) { App.Log.Error("Uygulama hatası", e); return Fail(p, "Beklenmeyen hata: " + e.Message); }
        finally { _busy.Release(); }
    }

    ApplyResult Fail(GpuProfile p, string reason, GkMask fields = GkMask.None)
    {
        try { Rollback(p.Gpu); } catch (Exception e) { App.Log.Error("Geri yükleme hatası", e); }
        p.Disabled = true; p.DisabledReason = reason;
        SafeStore.Update("status.ini", d => { d["pending"] = "0"; d["failedName"] = p.Name; d["failedReason"] = reason; d["failedNotified"] = "1"; });
        App.Log.Error($"Profil başarısız, önceki ayar geri yüklendi: {p.Name}: {reason}");
        ProfileFailed?.Invoke(p.Name, reason);
        return new(false, reason + "\nÖnceki kararlı ayar geri yüklendi, profil devre dışı bırakıldı.", fields);
    }

    /// <summary>Tüm GPU ayarlarını sürücü varsayılanına döndürür ve bunu yeni kararlı ayar yapar.</summary>
    public ApplyResult ResetToDefaults(int gpu)
    {
        StopSoftwareFan(false);
        int fail = GpuNative.gk_reset(gpu);
        if (GpuNative.gk_read(gpu, out var now, 0) == 0)
            SafeStore.Write($"stable{gpu}.ini", SafeStore.StateToIni(now, FullMask(_caps[gpu], now), "default"));
        SafeStore.Update("status.ini", d => { d["pending"] = "0"; d["startupEnabled"] = "0"; });
        return fail == 0 ? new(true, "Varsayılan ayarlara dönüldü") : new(false, $"Şu ayarlar sıfırlanamadı: {(GkMask)fail}", (GkMask)fail);
    }

    /// <summary>Yalnızca en son doğrulanmış (kararlı) profil Windows açılışında uygulanabilir.</summary>
    public ApplyResult SetStartupProfile(GpuProfile? p)
    {
        if (p == null) { SafeStore.Update("status.ini", d => d["startupEnabled"] = "0"); return new(true, "Açılışta ayar uygulanmayacak"); }
        var stable = SafeStore.Read($"stable{p.Gpu}.ini");
        if (stable.GetValueOrDefault("name") != p.Name || p.Disabled)
            return new(false, "Açılışta yalnızca doğrulanmış ve en son uygulanan profil kullanılabilir. Önce profili uygulayıp doğrulayın.");
        var rec = EnsureRecovery();
        if (rec != null) return new(false, rec);
        SafeStore.Write($"startup{p.Gpu}.ini", stable);
        SafeStore.Update("status.ini", d => { d["startupEnabled"] = "1"; d["startupName"] = p.Name; d["pendingGpu"] = p.Gpu.ToString(); });
        return new(true, "Bu profil Windows açılışında, bekçi tarafından izlenerek uygulanacak");
    }

    /// <summary>Uygulama açılışında çağrılır: kurtarma bileşenlerinin önceki oturumda bildirdiği hata varsa döner.</summary>
    public (string Name, string Reason)? TakePreviousFailure()
    {
        var st = SafeStore.Read("status.ini");
        if (st.GetValueOrDefault("failedNotified") == "0" && st.TryGetValue("failedName", out var n))
        {
            SafeStore.Update("status.ini", d => d["failedNotified"] = "1");
            return (n, st.GetValueOrDefault("failedReason") ?? "");
        }
        return null;
    }
}
