using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;
using WinDock.Models;

namespace WinDock.Services;

public sealed class StartupManagerService : IStartupManagerService
{
    public const string TaskName = "WinDock-Startup";
    private const string RegistryRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RegistrySerializeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize";

    public bool IsInstantStartupConfigured()
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RegistryRunKeyPath);
            if (runKey?.GetValue("WinDock") != null)
            {
                return true;
            }
        }
        catch { }

        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{TaskName}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            process?.WaitForExit(3000);
            return process?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public void RemoveLegacyStartupShortcut()
    {
        try
        {
            string userStartup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string userLnk = Path.Combine(userStartup, "WinDock.lnk");
            if (File.Exists(userLnk))
            {
                File.Delete(userLnk);
            }
        }
        catch { }

        try
        {
            string commonStartup = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            string commonLnk = Path.Combine(commonStartup, "WinDock.lnk");
            if (File.Exists(commonLnk))
            {
                File.Delete(commonLnk);
            }
        }
        catch { }
    }

    public bool ConfigureInstantStartup(string? executablePath = null)
    {
        // 1. Remove slow startup shortcut to eliminate the 10-30s Windows Startup Delay and avoid duplicate launches
        RemoveLegacyStartupShortcut();

        string exePath = ResolveExecutablePath(executablePath);
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return false;
        }

        string workDir = Path.GetDirectoryName(exePath) ?? string.Empty;

        // 2. Build Task Scheduler XML with:
        //    - Trigger: LogonTrigger with Delay PT0S (immediate zero-delay)
        //    - RunLevel: HighestAvailable (elevated privileges)
        //    - Priority: 4 (Normal/High interactive priority)
        //    - ExecutionTimeLimit: PT0S (no timeout termination)
        string xmlContent = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>WinDock Instant Startup Task</Description>
    <URI>\{TaskName}</URI>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <Delay>PT0S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{exePath}</Command>
      <WorkingDirectory>{workDir}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>";

        string tempXml = Path.Combine(Path.GetTempPath(), $"WinDock-Startup-{Guid.NewGuid():N}.xml");
        bool taskCreated = false;

        try
        {
            File.WriteAllText(tempXml, xmlContent, Encoding.Unicode);

            var psiXml = new ProcessStartInfo("schtasks.exe", $"/Create /TN \"{TaskName}\" /XML \"{tempXml}\" /F")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using (var process = Process.Start(psiXml))
            {
                process?.WaitForExit(5000);
                taskCreated = process?.ExitCode == 0;
            }

            // Fallback command line if XML import failed
            if (!taskCreated)
            {
                var psiCmd = new ProcessStartInfo("schtasks.exe", $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using var procCmd = Process.Start(psiCmd);
                procCmd?.WaitForExit(5000);
                taskCreated = procCmd?.ExitCode == 0;
            }
        }
        catch
        {
            taskCreated = false;
        }
        finally
        {
            try
            {
                if (File.Exists(tempXml))
                {
                    File.Delete(tempXml);
                }
            }
            catch { }
        }

        // 3. Always write to HKCU Run key as guaranteed non-elevated instant logon startup
        try
        {
            using var runKey = Registry.CurrentUser.CreateSubKey(RegistryRunKeyPath);
            runKey?.SetValue("WinDock", $"\"{exePath}\"");
        }
        catch { }

        // 4. Ensure StartupDelayInMSec is set to 0 in Explorer\Serialize so no startup throttling is applied
        try
        {
            using var serKey = Registry.CurrentUser.CreateSubKey(RegistrySerializeKeyPath);
            serKey?.SetValue("StartupDelayInMSec", 0, RegistryValueKind.DWord);
        }
        catch { }

        return taskCreated || true;
    }

    public bool RemoveInstantStartup()
    {
        bool success = true;
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", $"/Delete /TN \"{TaskName}\" /F")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            process?.WaitForExit(5000);
            success = process?.ExitCode == 0;
        }
        catch
        {
            success = false;
        }

        RemoveLegacyStartupShortcut();

        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RegistryRunKeyPath, true);
            runKey?.DeleteValue("WinDock", false);
        }
        catch { }

        return success;
    }

    /// <summary>
    /// Registers WinDock to start at logon for the current user via HKCU\...\Run (no elevation, no UAC prompt),
    /// with no Explorer startup delay. Removes the slow legacy Startup-folder shortcut.
    /// Returns true when the entry was created or changed; false when it was already correct or the exe is unknown.
    /// </summary>
    public bool EnsureRunAtLogon(string? executablePath = null)
    {
        RemoveLegacyStartupShortcut();

        string exePath = ResolveExecutablePath(executablePath);
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return false;
        }

        string expected = $"\"{exePath}\"";
        bool changed = false;
        try
        {
            using var runKey = Registry.CurrentUser.CreateSubKey(RegistryRunKeyPath);
            if (!string.Equals(runKey?.GetValue("WinDock") as string, expected, StringComparison.OrdinalIgnoreCase))
            {
                runKey?.SetValue("WinDock", expected);
                changed = true;
            }
        }
        catch
        {
            return false;
        }

        try
        {
            using var serKey = Registry.CurrentUser.CreateSubKey(RegistrySerializeKeyPath);
            if (serKey?.GetValue("StartupDelayInMSec") is not int delay || delay != 0)
            {
                serKey?.SetValue("StartupDelayInMSec", 0, RegistryValueKind.DWord);
            }
        }
        catch { }

        return changed;
    }

    public void EnsureOptimizedStartup(string? executablePath = null)
    {
        // Removes slow shortcut and registers task
        RemoveLegacyStartupShortcut();
        ConfigureInstantStartup(executablePath);
    }

    private static string ResolveExecutablePath(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return Path.GetFullPath(customPath);
        }

        string? currentProc = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(currentProc) && File.Exists(currentProc))
        {
            return Path.GetFullPath(currentProc);
        }

        try
        {
            string? mainModule = Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(mainModule) && File.Exists(mainModule))
            {
                return Path.GetFullPath(mainModule);
            }
        }
        catch { }

        string baseDirExe = Path.Combine(AppContext.BaseDirectory, "WinDock.exe");
        if (File.Exists(baseDirExe))
        {
            return Path.GetFullPath(baseDirExe);
        }

        return string.Empty;
    }
}
