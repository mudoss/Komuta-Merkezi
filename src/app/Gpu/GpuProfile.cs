namespace GpuKontrol.Gpu;

public enum FanMode { Auto, Manual, Curve, SoftwareCurve }   // SoftwareCurve: Afterburner gibi, uygulama sıcaklığa göre 5 sn'de bir hız ayarlar
public sealed record FanPoint(int Temp, int Speed);

/// <summary>Null olan alan "değiştirme / sürücü varsayılanı" demektir. Birimler: MHz, mV, yüzde.</summary>
public sealed class GpuProfile
{
    public string Name { get; set; } = "Profil";
    public int Gpu { get; set; }
    public int? MinClock { get; set; }
    public int? MaxClock { get; set; }
    public int? Voltage { get; set; }
    public int? VramClock { get; set; }
    public int? PowerLimit { get; set; }
    public int? TempLimit { get; set; }     // yalnızca NVIDIA (°C)
    public int? LockClock { get; set; }     // yalnızca NVIDIA: saat tavanı (MHz)
    public FanMode FanMode { get; set; } = FanMode.Auto;
    public int ManualFanPercent { get; set; } = 50;
    public List<FanPoint> FanCurve { get; set; } = new();
    public bool? ZeroRpm { get; set; }
    /// <summary>Başarısız olan profil devre dışı bırakılır; kullanıcı elle yeniden etkinleştirene kadar uygulanmaz.</summary>
    public bool Disabled { get; set; }
    public string? DisabledReason { get; set; }
}

public sealed record ApplyResult(bool Success, string Message, GkMask FailedFields = GkMask.None);

public static class GpuLimits
{
    /// <summary>Profili donanım/sürücü aralıklarına karşı doğrular; sessizce kırpmaz, hata listesi döner.</summary>
    public static List<string> Validate(GpuProfile p, GkCaps c)
    {
        var e = new List<string>();
        void Range(string n, int? v, int lo, int hi, int supported)
        {
            if (v is not int x) return;
            if (supported == 0) e.Add($"{n}: bu GPU/sürücü desteklemiyor");
            else if (x < lo || x > hi) e.Add($"{n}: {x}, izin verilen aralık {lo}–{hi}");
        }
        Range("Çekirdek min saat", p.MinClock, c.MinClockLo, c.MinClockHi, c.Gfx * (1 - c.Nvidia));
        Range("Çekirdek maks saat", p.MaxClock, c.MaxClockLo, c.MaxClockHi, c.Gfx);
        Range("Voltaj", p.Voltage, c.VoltLo, c.VoltHi, c.Gfx * (1 - c.Nvidia));
        Range("Bellek saati", p.VramClock, c.VramLo, c.VramHi, c.Vram);
        Range("Güç limiti", p.PowerLimit, c.PowerLo, c.PowerHi, c.Power);
        Range("Sıcaklık limiti", p.TempLimit, c.TempLo, c.TempHi, c.Temp);
        Range("Saat tavanı", p.LockClock, c.LockLo, c.LockHi, c.Lock);
        if (p.MinClock is int mn && p.MaxClock is int mx && mn > mx) e.Add("Min saat, maks saatten büyük olamaz");
        if (p.ZeroRpm != null && c.ZeroRpm == 0) e.Add("Zero RPM: bu GPU/sürücü desteklemiyor");
        if (p.FanMode != FanMode.Auto && c.Fan == 0) e.Add("Fan kontrolü: bu GPU/sürücü desteklemiyor");
        if (p.FanMode == FanMode.Curve && c.Nvidia != 0) e.Add("NVIDIA'da donanım fan eğrisi yok; yazılımsal eğriyi seçin");
        if (p.FanMode == FanMode.Manual && (p.ManualFanPercent < c.FanSpeedLo || p.ManualFanPercent > c.FanSpeedHi))
            e.Add($"Fan hızı: {p.ManualFanPercent}, izin verilen aralık {c.FanSpeedLo}–{c.FanSpeedHi}");
        if (p.FanMode is FanMode.Curve or FanMode.SoftwareCurve)
        {
            for (int i = 0; i < p.FanCurve.Count; i++)
            {
                var f = p.FanCurve[i];
                if (f.Temp < c.FanTempLo || f.Temp > c.FanTempHi || f.Speed < c.FanSpeedLo || f.Speed > c.FanSpeedHi)
                    e.Add($"Fan noktası {i + 1}: sıcaklık {c.FanTempLo}–{c.FanTempHi}, hız {c.FanSpeedLo}–{c.FanSpeedHi} aralığında olmalı");
                if (i > 0 && (f.Temp < p.FanCurve[i - 1].Temp || f.Speed < p.FanCurve[i - 1].Speed))
                    e.Add($"Fan noktası {i + 1}: sıcaklık ve hız azalmamalı");
            }
        }
        return e;
    }
}
