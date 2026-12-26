using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace GpuKontrol.Core;

/// <summary>Windows ile başlatma: yönetici hakkıyla, UAC sormadan (görev zamanlayıcı).</summary>
internal static class StartupTask
{
    const string Name = "GpuKontrol\\Startup";

    public static string Set(bool on)
    {
        if (!on) return Run($"/Delete /F /TN \"{Name}\"");

        // schtasks'ın komut satırı varsayılanları pilde başlatmaz ve görevi 72 saat sonra sonlandırır;
        // bu yüzden görev XML ile tanımlanır. XML, exe'nin klasörüne yazılır (Program Files korumalıdır).
        string exe = Environment.ProcessPath!, dir = Path.GetDirectoryName(exe)!;
        string xml = Path.Combine(dir, $"startup-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xml, Xml(exe, dir, WindowsIdentity.GetCurrent().Name), Encoding.Unicode);
            return Run($"/Create /F /TN \"{Name}\" /XML \"{xml}\"");
        }
        catch (Exception e) { return e.Message; }
        finally { try { File.Delete(xml); } catch { } }
    }

    static string Xml(string exe, string dir, string user) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Triggers>
            <LogonTrigger><UserId>{SecurityElement.Escape(user)}</UserId></LogonTrigger>
          </Triggers>
          <Principals>
            <Principal id="Author">
              <UserId>{SecurityElement.Escape(user)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>HighestAvailable</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{SecurityElement.Escape(exe)}</Command>
              <WorkingDirectory>{SecurityElement.Escape(dir)}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;

    static string Run(string args)
    {
        var psi = new ProcessStartInfo("schtasks", args)
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        try { using var p = Process.Start(psi)!; string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit(15000); return p.ExitCode == 0 ? "OK" : o; }
        catch (Exception e) { return e.Message; }
    }
}
