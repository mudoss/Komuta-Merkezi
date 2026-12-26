using GpuKontrol.Gpu;
using GpuKontrol.Osd;

namespace GpuKontrol.Settings;

/// <summary>
/// Kullanıcının MSI Afterburner ve RTSS ayarlarından (RX 6700 XT) aktarılan "mudoss" varsayılanları.
/// OC/UV değerleri YALNIZCA profil olarak eklenir; donanıma otomatik uygulanmaz ve doğrulanmadan açılışta kullanılamaz.
/// </summary>
internal static class MudossDefaults
{
    public const string Name = "mudoss";
    public const int Version = 8;

    /// <summary>RTSS/Afterburner görünümü: kategori başına tek satır, sarı değerler, renkli etiketler, grafik API adı ve kare süresi grafiği.</summary>
    static OsdLayout CompactLayout()
    {
        var order = new[]
        {
            OsdStat.Time, OsdStat.GpuTemp, OsdStat.GpuJunction, OsdStat.GpuUsage, OsdStat.GpuClock, OsdStat.Fan, OsdStat.GpuPower, OsdStat.GpuVoltage,
            OsdStat.Vram, OsdStat.GpuMemClock, OsdStat.CpuTemp, OsdStat.CpuUsage, OsdStat.CpuFreq, OsdStat.CpuPower, OsdStat.Ram, OsdStat.Fps, OsdStat.Frametime, OsdStat.FrametimeGraph
        };
        var items = order.Select(o => new OsdItem { Stat = o, Visible = true }).ToList();
        foreach (var st in Enum.GetValues<OsdStat>()) if (items.All(i => i.Stat != st)) items.Add(new OsdItem { Stat = st, Visible = false });
        return new OsdLayout
        {
            Name = Name, Style = OsdStyle.Compact, FontFamily = "pack://application:,,,/Fonts/#Unispace", FontSize = 11, Scale = 2.0, LineSpacing = 1.0, StrokeWidth = 1.2,
            TextColor = "#FFF2F207", BackColor = "#00000000",                         // RTSS BaseColor F2F207 (sarı), arka plan yok
            GpuColor = "#FF1E9E4A", CpuColor = "#FF1E88E5", RamColor = "#FF1E88E5", FpsColor = "#FFC98B8B", TimeColor = "#FFF2F207", FpsValueColor = "#FFFFFFFF",
            Corner = OsdCorner.TopLeft, MarginX = 2, MarginY = 2, Items = items
        };
    }

    /// <summary>Sürüm 2 → 3: sınırlayıcıyı kapat, OSD'nin en üstüne saati ekle. Kullanıcının diğer değişikliklerine dokunmaz.</summary>
    public static void Migrate(AppSettings s)
    {
        var l = s.OsdLayouts.FirstOrDefault(x => x.Name == Name);
        if (s.SeedVersion < 3)
        {
            s.LimiterEnabled = false;
            if (l != null)
            {
                var t = l.Items.FirstOrDefault(i => i.Stat == OsdStat.Time) ?? new OsdItem { Stat = OsdStat.Time };
                l.Items.Remove(t); t.Visible = true; l.Items.Insert(0, t);
            }
        }
        if (s.SeedVersion < 4)
        {
            s.Language = "auto";                         // dil sistemden
            if (l != null) l.TextColor = "#FFFFFFFF";    // etiketler artık kategori renginde, değerler beyaz
        }
        if (s.SeedVersion < 5)
        {
            s.OsdLayouts.RemoveAll(x => x.Name == Name); s.OsdLayouts.Add(CompactLayout()); s.ActiveOsdLayout = Name;   // RTSS benzeri kompakt görünüm
        }
        if (s.SeedVersion < 6)
        {
            var m = s.OsdLayouts.FirstOrDefault(x => x.Name == Name);
            if (m != null) m.StrokeWidth = 1.2;
        }
        if (s.SeedVersion < 7)
        {
            // Unispace artık uygulamaya gömülü; eski "Unispace, Consolas" / "Unispace" referanslarını gömülü fonta çevir.
            foreach (var layout in s.OsdLayouts)
            {
                if (string.IsNullOrWhiteSpace(layout.FontFamily)) continue;
                if (layout.FontFamily.Contains("Unispace", StringComparison.OrdinalIgnoreCase) && !layout.FontFamily.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
                    layout.FontFamily = "pack://application:,,,/Fonts/#Unispace";
            }
        }
        if (s.SeedVersion < 8 && s.StartupGpuProfile == Name)
            s.StartupGpuProfile = null;                 // mudoss açılışta kendiliğinden uygulanmaz; profil durur, elle seçilir
        s.SeedVersion = Version;
    }

    public static void Apply(AppSettings s)
    {
        s.SeedVersion = Version;
        s.OsdLayouts.RemoveAll(l => l.Name == Name); s.FpsPresets.RemoveAll(p => p.Name == "mudoss (RTSS 30)"); s.GpuProfiles.RemoveAll(p => p.Name == Name);

        // --- OSD: Afterburner kaynak sırası + RTSS yazı/renk/konum ayarları ---
        s.OsdLayouts.Add(CompactLayout());
        s.ActiveOsdLayout = Name;

        // --- FPS: genel limit 30 hazır, sınırlayıcı KAPALI başlar; End tuşuyla açılır. ---
        s.FpsPresets.Add(new FpsPreset { Name = "mudoss (RTSS 30)", Fps = 30 });
        s.GlobalFpsLimit = 30; s.LimiterEnabled = false;

        // --- GPU: Afterburner Startup/Profile1 değerleri (kararlılığı doğrulanmadı) ---
        s.GpuProfiles.Add(new GpuProfile
            {
                Name = Name, Gpu = 0, MaxClock = 2665, VramClock = 2150, Voltage = 1125, PowerLimit = 10,
                FanMode = FanMode.SoftwareCurve,   // Afterburner: yazılımsal eğri, 5 sn'de bir
                FanCurve = new() { new(40, 20), new(50, 40), new(60, 50), new(65, 60), new(68, 65), new(70, 100) }
            });
        s.ActiveGpuProfile = Name;
        s.StartupGpuProfile = null;                    // açılışta sürücü varsayılanı; profil yalnızca elle uygulanır
        s.SensorIntervalMs = 1000;                     // HwPollPeriod = 1000

        // --- Genel (Afterburner Profiles\MSIAfterburner.cfg) ---
        s.Language = "auto"; s.StartMinimized = true; s.StartWithWindows = true;
        Core.StartupTask.Set(true);
        s.Hotkeys["ToggleOsd"] = "Home";               // OSDToggleHotkey = 00080024h
        s.Hotkeys["ToggleLimiter"] = "End";            // LimiterToggleHotkey = 00080023h
    }
}
