using System.Globalization;

namespace GpuKontrol.Core;

/// <summary>Türkçe/İngilizce metinler. "auto" sistem dilini izler; Türkçe dışındaki tüm diller İngilizce'ye düşer.</summary>
public static class Loc
{
    public static string Lang { get; private set; } = "en";
    public static event Action? Changed;

    public static void Set(string setting)
    {
        Lang = setting is "tr" or "en" ? setting : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
        Changed?.Invoke();
    }

    static readonly Dictionary<string, (string Tr, string En)> S = new()
    {
        ["app.title"] = ("Komuta Merkezi", "Command Center"),
        ["nav.dashboard"] = ("Pano", "Dashboard"), ["nav.gpu"] = ("Pano", "Dashboard"), ["nav.monitor"] = ("İzleme", "Monitoring"),
        ["nav.fps"] = ("FPS Sınırlayıcı", "FPS Limiter"), ["nav.osd"] = ("OSD", "OSD"), ["nav.profiles"] = ("Profiller", "Profiles"),
        ["nav.settings"] = ("Ayarlar", "Settings"),
        ["common.apply"] = ("Uygula", "Apply"), ["common.reset"] = ("Sıfırla", "Reset"), ["common.save"] = ("Kaydet", "Save"),
        ["common.delete"] = ("Sil", "Delete"), ["common.import"] = ("İçe aktar", "Import"), ["common.export"] = ("Dışa aktar", "Export"),
        ["common.unsupported"] = ("Bu GPU/sürücü desteklemiyor", "Not supported by this GPU/driver"),
        ["common.sample"] = ("Örnek değerler", "Sample values"),
        ["osd.enable"] = ("OSD açık", "OSD enabled"), ["osd.layout"] = ("Düzen", "Layout"),
        ["fps.enable"] = ("FPS sınırlayıcı açık", "FPS limiter enabled"), ["fps.limit"] = ("FPS sınırı", "FPS limit"),
        ["gpu.failed"] = ("Ayar başarısız oldu; önceki ayarlar geri yüklendi", "Settings failed; previous settings restored"),
    };

    public static string T(string key) => S.TryGetValue(key, out var v) ? (Lang == "tr" ? v.Tr : v.En) : key;
}
