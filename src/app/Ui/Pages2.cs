using System.Windows;
using System.Windows.Controls;
using GpuKontrol.Core;
using Microsoft.Win32;

namespace GpuKontrol;

/// <summary>Pano sayfasındaki FPS sınırlayıcı: aç/kapat ve FPS değeri.</summary>
internal sealed class FpsPanel : UserControl
{
    public FpsPanel()
    {
        var on = Ui.Ui.Check(Loc.T("fps.enable"), App.Settings.LimiterEnabled, Actions.SetLimiter);
        var limit = Ui.Ui.Input(App.Settings.GlobalFpsLimit.ToString("0.##"), v =>
        { if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) && f is >= 10 and <= 1000) Actions.SetFpsLimit(f); }, 80);
        bool tr = Loc.Lang == "tr";
        var modes = new[] { tr ? "Düşük gecikme" : "Low latency", tr ? "Düz frametime" : "Flat frametime" };
        var mode = Ui.Ui.Combo(modes, modes[App.Settings.LimiterFlatPacing ? 1 : 0], v =>
        { App.Settings.LimiterFlatPacing = v == modes[1]; App.Link.FlatPacing = App.Settings.LimiterFlatPacing; App.Settings.Save(); }, 160);
        Content = Ui.Ui.Frame(Ui.Ui.Row(on, limit, Ui.Ui.Text("FPS", 12, true), mode), 14);

        // Kısayol veya tepsiden değişince ekran da güncellenir
        void Sync() { on.IsChecked = App.Settings.LimiterEnabled; if (!limit.IsKeyboardFocused) limit.Text = App.Settings.GlobalFpsLimit.ToString("0.##"); }
        Loaded += (_, _) => { Actions.StateChanged -= Sync; Actions.StateChanged += Sync; Sync(); };
        Unloaded += (_, _) => Actions.StateChanged -= Sync;
    }
}

/// <summary>Vulkan örtük katmanını kullanıcı düzeyinde (HKCU) kaydeder/kaldırır. Katman, oyuna enjeksiyon yapmaz.</summary>
internal static class VulkanLayer
{
    // Kayıt HKLM'dedir: yönetici olarak çalışan oyunlarda Vulkan yükleyicisi HKCU'daki katmanları hiç okumaz.
    const string Key = @"Software\Khronos\Vulkan\ImplicitLayers";
    static string Manifest(string name) => Path.Combine(AppContext.BaseDirectory, "Hook", name);
    static readonly (string Name, RegistryView View)[] Layers = { ("GpuKontrolVk64.json", RegistryView.Registry64), ("GpuKontrolVk32.json", RegistryView.Registry32) };

    public static bool IsEnabled => Layers.Any(l =>
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, l.View);
        using var k = root.OpenSubKey(Key);
        return File.Exists(Manifest(l.Name)) && k?.GetValue(Manifest(l.Name)) is int;
    });

    /// <summary>Eski derleme klasörlerinden kalan kayıtlar ve eski HKCU kayıtları silinir: aynı adlı
    /// katmanlardan yalnızca biri yüklendiği için eskisi yenisinin yerine geçebilir.</summary>
    public static void CleanStale()
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (var l in Layers)
                try
                {
                    using var root = RegistryKey.OpenBaseKey(hive, l.View);
                    using var k = root.OpenSubKey(Key, true);
                    if (k == null) continue;
                    foreach (var v in k.GetValueNames())
                    {
                        string file = v[(v.LastIndexOf('\\') + 1)..];
                        bool ours = Layers.Any(x => x.Name.Equals(file, StringComparison.OrdinalIgnoreCase));
                        bool current = hive == RegistryHive.LocalMachine && v.Equals(Manifest(l.Name), StringComparison.OrdinalIgnoreCase);
                        if (ours && !current) k.DeleteValue(v, false);
                    }
                }
                catch (Exception e) { App.Log.Error("Eski Vulkan kayıtları", e); }
    }

    public static string Set(bool on)
    {
        try
        {
            CleanStale();
            foreach (var l in Layers)
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, l.View);
                using var k = root.CreateSubKey(Key);
                if (on && File.Exists(Manifest(l.Name))) k.SetValue(Manifest(l.Name), 0, RegistryValueKind.DWord);
                else k.DeleteValue(Manifest(l.Name), false);
            }
            bool tr = Loc.Lang == "tr";
            return on ? (tr ? "Vulkan katmanı kaydedildi." : "Vulkan layer registered.") : (tr ? "Vulkan katmanı kaldırıldı." : "Vulkan layer removed.");
        }
        catch (Exception e) { App.Log.Error("Vulkan katmanı", e); return e.Message; }
    }
}
