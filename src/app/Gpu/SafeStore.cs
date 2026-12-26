using System.Globalization;

namespace GpuKontrol.Gpu;

/// <summary>
/// %ProgramData%\GpuKontrol altındaki kurtarma durumu. Biçim, native/watchdog/main.cpp ile aynıdır (anahtar=değer).
/// status.ini: pending/bootPending işaretleri, failed*, startupEnabled. stable{N}.ini: son kararlı ayar.
/// </summary>
internal static class SafeStore
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GpuKontrol");

    public static Dictionary<string, string> Read(string file)
    {
        TryRead(file, out var d);
        return d;
    }

    /// <summary>false: dosya var ama okunamadı (boş sayılmamalı). Dosya hiç yoksa true ve boş sözlük.</summary>
    public static bool TryRead(string file, out Dictionary<string, string> d)
    {
        d = new();
        string p = Path.Combine(Dir, file);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                foreach (var l in File.ReadAllLines(p)) { int i = l.IndexOf('='); if (i > 0) d[l[..i]] = l[(i + 1)..]; }
                return true;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
            catch (Exception e)
            {
                if (attempt < 3) { Thread.Sleep(50); d.Clear(); continue; }   // bekçi o an yazıyor olabilir
                App.Log.Error($"{file} okunamadı", e); return false;
            }
        }
    }

    public static void Write(string file, Dictionary<string, string> d)
    {
        Directory.CreateDirectory(Dir);
        string p = Path.Combine(Dir, file), tmp = p + ".tmp";
        File.WriteAllLines(tmp, d.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}"));
        File.Move(tmp, p, true);
    }

    /// <summary>Okunamayan dosyanın üstüne yazılmaz (bilgiler silinmesin); false döner.</summary>
    public static bool Update(string file, Action<Dictionary<string, string>> change)
    {
        if (!TryRead(file, out var d)) return false;
        change(d); Write(file, d); return true;
    }

    public static unsafe Dictionary<string, string> StateToIni(GkState s, GkMask mask, string name)
    {
        var d = new Dictionary<string, string> { ["name"] = name };
        string I(int v) => v.ToString(CultureInfo.InvariantCulture);
        if (mask.HasFlag(GkMask.MinClock)) d["minClock"] = I(s.MinClock);
        if (mask.HasFlag(GkMask.MaxClock)) d["maxClock"] = I(s.MaxClock);
        if (mask.HasFlag(GkMask.Voltage)) d["voltage"] = I(s.Voltage);
        if (mask.HasFlag(GkMask.VramClock)) d["vramClock"] = I(s.VramClock);
        if (mask.HasFlag(GkMask.Power)) d["powerLimit"] = I(s.PowerLimit);
        if (mask.HasFlag(GkMask.ZeroRpm)) d["zeroRpm"] = I(s.ZeroRpm);
        if (mask.HasFlag(GkMask.TempLimit)) d["tempLimit"] = I(s.TempLimit);
        if (mask.HasFlag(GkMask.LockClock)) d["lockClock"] = I(s.LockClock);
        if (mask.HasFlag(GkMask.FanCurve))
        {
            d["fanCount"] = I(s.FanCount);
            for (int i = 0; i < s.FanCount; i++) { d[$"fanTemp{i}"] = I(s.FanTemp[i]); d[$"fanSpeed{i}"] = I(s.FanSpeed[i]); }
        }
        return d;
    }
}
