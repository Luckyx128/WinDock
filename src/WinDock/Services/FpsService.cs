using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading.Tasks;

namespace WinDock.Services;

/// <summary>
/// Frames per second of one process, from Intel PresentMon (MIT, shipped next to the exe in "PresentMon\").
/// PresentMon reads the DXGI/D3D present events through ETW, which needs an administrator or a member of the
/// "Performance Log Users" group (SID S-1-5-32-559). Runs only while the in-game panel is shown.
/// </summary>
public sealed class FpsService
{
    public enum FpsState { Off, Running, NeedsPermission, Missing, Failed }

    public const string PerformanceLogUsersSid = "S-1-5-32-559";
    private const string SessionName = "WinDockFps";

    public static string ExePath => Path.Combine(AppContext.BaseDirectory, "PresentMon", "PresentMon.exe");

    /// <summary>Set after the group was granted in this run: the new group only counts after signing in again.</summary>
    public static bool PermissionPendingSignIn { get; private set; }

    private readonly object _lock = new();
    private readonly List<double> _frameMs = new();
    private readonly Stopwatch _sinceLastFrame = new();
    private Process? _process;
    private int _pid;
    private int _column = -1;

    public FpsState State { get; private set; } = FpsState.Off;

    /// <summary>True when this account can start the ETW session now (admin token or group in the token).</summary>
    public static bool HasPermission()
    {
        try
        {
            var principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
            return principal.IsInRole(new SecurityIdentifier(PerformanceLogUsersSid)) || principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    /// <summary>Starts measuring a process; a no-op when that process is already measured.</summary>
    public void Start(int pid)
    {
        lock (_lock)
        {
            if (_process != null && _pid == pid && !_process.HasExited) return;
        }
        Stop();
        if (!File.Exists(ExePath)) { State = FpsState.Missing; return; }
        if (!HasPermission()) { State = FpsState.NeedsPermission; return; }

        var psi = new ProcessStartInfo(ExePath,
            $"--process_id {pid} --output_stdout --v1_metrics --no_console_stats --no_track_input --no_track_gpu " +
            $"--terminate_on_proc_exit --session_name {SessionName} --stop_existing_session")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        try
        {
            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            process.OutputDataReceived += (_, e) => { if (e.Data != null) OnLine(e.Data); };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null && e.Data.Contains("access denied", StringComparison.OrdinalIgnoreCase)) State = FpsState.NeedsPermission;
            };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            lock (_lock)
            {
                _process = process;
                _pid = pid;
                _column = -1;
                _frameMs.Clear();
                _sinceLastFrame.Reset();
            }
            State = FpsState.Running;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("[Fps] start failed: " + ex.Message);
            State = FpsState.Failed;
        }
    }

    public void Stop()
    {
        Process? process;
        lock (_lock)
        {
            process = _process;
            _process = null;
            _pid = 0;
            _frameMs.Clear();
        }
        if (State == FpsState.Running) State = FpsState.Off;
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(); } catch { }
        process.Dispose();
        // A killed PresentMon leaves its ETW session running: close it by name.
        Task.Run(() =>
        {
            try
            {
                using var stop = Process.Start(new ProcessStartInfo(ExePath, $"--terminate_existing_session --session_name {SessionName}")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
                stop?.WaitForExit(5000);
            }
            catch { }
        });
    }

    /// <summary>Frames per second over about the last second of frames, or null without recent frames.</summary>
    public double? CurrentFps
    {
        get
        {
            lock (_lock)
            {
                if (_frameMs.Count == 0 || _sinceLastFrame.Elapsed > TimeSpan.FromSeconds(2)) return null;
                return Average(_frameMs);
            }
        }
    }

    /// <summary>FPS from frame times (ms), newest last: count of the newest frames that fill one second.</summary>
    internal static double? Average(IReadOnlyList<double> frameMs)
    {
        double sum = 0;
        int count = 0;
        for (int i = frameMs.Count - 1; i >= 0 && sum < 1000; i--)
        {
            sum += frameMs[i];
            count++;
        }
        return sum > 0 ? count * 1000.0 / sum : null;
    }

    private void OnLine(string line)
    {
        lock (_lock)
        {
            if (_column < 0)
            {
                _column = Array.IndexOf(line.Split(','), "MsBetweenPresents");
                return;
            }
            var cells = line.Split(',');
            if (_column >= cells.Length ||
                !double.TryParse(cells[_column], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ms) ||
                ms <= 0 || ms > 5000)
                return;
            _frameMs.Add(ms);
            if (_frameMs.Count > 1000) _frameMs.RemoveRange(0, _frameMs.Count - 1000);
            _sinceLastFrame.Restart();
        }
    }

    /// <summary>
    /// Adds this account to "Performance Log Users" through an elevated PowerShell (Windows asks for the administrator
    /// password). Returns false when the prompt was refused or the command failed.
    /// </summary>
    public static async Task<bool> RequestPermissionAsync()
    {
        string member = $"{Environment.UserDomainName}\\{Environment.UserName}".Replace("'", "''");
        string command =
            $"try {{ Add-LocalGroupMember -SID '{PerformanceLogUsersSid}' -Member '{member}' -ErrorAction Stop }} " +
            "catch [Microsoft.PowerShell.Commands.MemberExistsException] { } catch { exit 1 }";
        try
        {
            using var process = Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -WindowStyle Hidden -Command \"{command}\"")
            { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            if (process == null) return false;
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) return false;
            PermissionPendingSignIn = true;
            return true;
        }
        catch (Win32Exception) { return false; } // UAC prompt cancelled
    }
}
