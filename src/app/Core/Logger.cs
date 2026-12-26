using System.Text;

namespace GpuKontrol.Core;

/// <summary>Basit dosya günlüğü: %LocalAppData%\GpuKontrol\logs. 1 MB'ı aşınca döner.</summary>
public sealed class Logger
{
    readonly string _path;
    readonly object _gate = new();
    public Logger()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GpuKontrol", "logs");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "gpukontrol.log");
        try { if (new FileInfo(_path).Length > 1_000_000) File.Move(_path, _path + ".old", true); } catch { }
    }
    public string Path_ => _path;
    public void Info(string m) => Write("INFO", m);
    public void Warn(string m) => Write("WARN", m);
    public void Error(string m, Exception? e = null) => Write("ERROR", e == null ? m : $"{m}: {e}");
    void Write(string level, string m)
    {
        lock (_gate)
            try { File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {m}{Environment.NewLine}", Encoding.UTF8); }
            catch { /* günlük yazılamıyorsa uygulama çalışmaya devam eder */ }
    }
}
