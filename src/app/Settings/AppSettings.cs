using System.Text.Json;
using GpuKontrol.Gpu;
using GpuKontrol.Osd;

namespace GpuKontrol.Settings;

public sealed class FpsPreset { public string Name { get; set; } = ""; public double Fps { get; set; } }

public sealed class AppSettings
{
    public string Language { get; set; } = "auto";           // auto (sistem) | tr | en
    /// <summary>auto (Windows sürümüne göre) | win10 (köşeli) | win11 (yumuşak köşeler)</summary>
    public string ThemeStyle { get; set; } = "auto";
    public int SensorIntervalMs { get; set; } = 1000;
    public int OsdIntervalMs { get; set; } = 500;          // OSD yenileme sıklığı (telemetriden bağımsız)
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public int SeedVersion { get; set; }
    /// <summary>Windows açılışında uygulanacak GPU profili (Afterburner'daki "başlangıçta uygula" gibi).</summary>
    public string? StartupGpuProfile { get; set; }

    public bool OsdEnabled { get; set; } = true;
    public string ActiveOsdLayout { get; set; } = "Varsayılan";
    public List<OsdLayout> OsdLayouts { get; set; } = new() { new OsdLayout() };

    /// <summary>Hiç dokunulmayacak programlar (exe adı): bağlanılmaz; OSD ve sınırlayıcı çalışmaz.</summary>
    public List<string> ExcludedPrograms { get; set; } = new();

    public bool LimiterEnabled { get; set; }
    public double GlobalFpsLimit { get; set; } = 60;
    public bool LimiterFlatPacing { get; set; }          // false: düşük gecikme
    /// <summary>Elle oluşturulan FPS sınırları (oyun adı vb.). Otomatik tarama/geçiş yoktur; seçimi kullanıcı yapar.</summary>
    public bool DriverAsked { get; set; }
    public List<FpsPreset> FpsPresets { get; set; } = new();
    public string? ActiveFpsPreset { get; set; }

    public List<GpuProfile> GpuProfiles { get; set; } = new();
    public string? ActiveGpuProfile { get; set; }

    public Dictionary<string, string> Hotkeys { get; set; } = new()
    {
        ["ToggleOsd"] = "Ctrl+Alt+O", ["ToggleLimiter"] = "Ctrl+Alt+L", ["NextOsdLayout"] = "Ctrl+Alt+N", ["NextFpsPreset"] = "Ctrl+Alt+F"
    };

    // ---------- Kayıt ----------
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GpuKontrol");
    static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new();
        }
        catch (Exception e)
        {
            App.Log.Error("Ayarlar okunamadı, yedekten denenecek", e);
            foreach (var b in Directory.GetFiles(Path.Combine(Dir, "backups"), "settings-*.json").OrderByDescending(x => x))
                try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(b), Json) ?? new(); } catch { }
        }
        return new();
    }

    /// <summary>Atomik kayıt + otomatik yedek (son 10).</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            if (File.Exists(FilePath))
            {
                string bdir = Path.Combine(Dir, "backups"); Directory.CreateDirectory(bdir);
                File.Copy(FilePath, Path.Combine(bdir, $"settings-{DateTime.Now:yyyyMMdd-HHmmss}.json"), true);
                foreach (var old in Directory.GetFiles(bdir, "settings-*.json").OrderByDescending(x => x).Skip(10)) File.Delete(old);
            }
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { App.Log.Error("Ayarlar kaydedilemedi", e); }
    }

    public OsdLayout ActiveLayout => OsdLayouts.FirstOrDefault(l => l.Name == ActiveOsdLayout) ?? OsdLayouts[0];

    public static void Export<T>(string path, T item) => File.WriteAllText(path, JsonSerializer.Serialize(item, Json));
    public static T? Import<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
}
