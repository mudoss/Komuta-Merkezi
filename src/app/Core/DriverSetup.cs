using System.Diagnostics;

namespace GpuKontrol.Core;

/// <summary>
/// CPU sıcaklığı, gücü ve çekirdek saatleri için PawnIO sürücüsü (LibreHardwareMonitor bunu kendisi getirmez).
/// Kurulum (setup) sessizce kurar; portable sürümde kullanıcı onaylarsa gömülü kurucu çalışır.
/// </summary>
internal static class DriverSetup
{
    public static bool CpuSensorsMissing() => App.Sensors.Sensors.Any(s => s.Role == Monitoring.SensorRole.CpuUsage) && !App.Sensors.Sensors.Any(s => s.Role == Monitoring.SensorRole.CpuTemp && s.Value.HasValue);

    public static bool IsInstalled()
    {
        using var k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
            .OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
        return k != null;
    }

    /// <summary>PawnIO'yu "Program ekle veya kaldır" listesinden gizler; sürücü çalışmaya devam eder.</summary>
    static void HideFromAppsList()
    {
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            try
            {
                using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
                using var k = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO", writable: true);
                k?.SetValue("SystemComponent", 1, Microsoft.Win32.RegistryValueKind.DWord);
            }
            catch (Exception e) { App.Log.Warn("PawnIO listeden gizlenemedi: " + e.Message); }
    }

    /// <summary>Programa gömülü resmi PawnIO 2.2.0 kurucusunu çalıştırır (internet ve winget gerekmez).</summary>
    public static (bool Ok, string Message) InstallPawnIo()
    {
        bool tr = Loc.Lang == "tr";
        string dir = Path.Combine(Path.GetTempPath(), "GpuKontrol-" + Guid.NewGuid().ToString("N")), exe = Path.Combine(dir, "PawnIO_setup.exe");
        try
        {
            Directory.CreateDirectory(dir);
            using (var res = typeof(DriverSetup).Assembly.GetManifestResourceStream("PawnIO_setup.exe")!)
            using (var file = File.Create(exe)) res.CopyTo(file);
            int code;
            // çalışırken dosya değiştirilemesin diye okuma kilidi tutulur ve özeti doğrulanır
            using (var held = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(held)) != "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032")
                    return (false, tr ? "Sürücü kurucusu doğrulanamadı." : "Driver installer failed verification.");
                using var p = Process.Start(new ProcessStartInfo(exe, "-install -silent") { UseShellExecute = false, CreateNoWindow = true })!;
                if (!p.WaitForExit(120000)) return (false, tr ? "Kurulum zaman aşımına uğradı." : "Setup timed out.");
                code = p.ExitCode;
            }
            App.Log.Info("PawnIO kurulumu çıkış kodu " + code);
            if (code is 0 or 3010) HideFromAppsList();
            return code switch
            {
                0 => (true, tr ? "Sürücü kuruldu. CPU değerleri için uygulamayı kapatıp yeniden aç." : "Driver installed. Restart the app to see CPU values."),
                3010 => (true, tr ? "Sürücü kuruldu. Bilgisayarı yeniden başlat." : "Driver installed. Restart the computer."),
                _ => (false, (tr ? "Kurulum başarısız, kod: " : "Setup failed, code: ") + code)
            };
        }
        catch (Exception e) { App.Log.Error("PawnIO kurulumu", e); return (false, e.Message); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
