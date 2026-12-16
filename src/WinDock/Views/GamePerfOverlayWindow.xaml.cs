using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinDock.Interop;
using WinDock.Models;
using WinDock.Services;
using WinDock.ViewModels;

namespace WinDock.Views;

/// <summary>
/// In-game performance panel: CPU use, GPU use and temperature, video memory, in the top-left corner of the monitor of
/// the fullscreen app, plus frames per second through PresentMon when this account may read them. Click-through and
/// never activated, so the game keeps the input. Samples every second only while shown.
/// </summary>
public partial class GamePerfOverlayWindow : Window
{
    private const int WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000, WS_EX_LAYERED = 0x00080000;
    private const int EdgeMargin = 14;

    private readonly IHardwareMonitorService _hardware;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly FpsService _fps = new();
    private bool _sampling;
    private int _tick;
    private HardwareMetrics? _lastMetrics;

    public GamePerfOverlayWindow(IHardwareMonitorService hardware)
    {
        InitializeComponent();
        _hardware = hardware;
        _timer.Tick += async (_, _) => await SampleAsync();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWL_EXSTYLE,
            new IntPtr(ex | Win32Interop.WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
    }

    /// <summary>Shows the panel over the monitor of the foreground (fullscreen) window and starts sampling.</summary>
    public void ShowOverGame()
    {
        var foreground = Win32Interop.GetForegroundWindow();
        var monitor = System.Windows.Forms.Screen.FromHandle(foreground).Bounds;
        Win32Interop.GetWindowThreadProcessId(foreground, out uint pid);
        if (pid != 0 && pid != (uint)Environment.ProcessId) _fps.Start((int)pid);
        if (!IsVisible) Show();
        UpdateLayout();
        Win32Interop.SetWindowPos(new WindowInteropHelper(this).Handle, Win32Interop.HWND_TOPMOST,
            monitor.Left + Scale(EdgeMargin), monitor.Top + Scale(EdgeMargin), 0, 0, Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
        _timer.Start();
        _ = SampleAsync();
    }

    public void HideOverlay()
    {
        _timer.Stop();
        _fps.Stop();
        _lastMetrics = null;
        if (IsVisible) Hide();
    }

    /// <summary>Text for given metrics (snapshot mode).</summary>
    public void SetMetrics(HardwareMetrics metrics, string? fps = null) => PerfText.Text = MainViewModel.GamePerfFormat(metrics, fps);

    /// <summary>"144" while frames arrive, "--" while measuring without frames, null when FPS is unavailable.</summary>
    private string? FpsText() => _fps.State == FpsService.FpsState.Running
        ? (_fps.CurrentFps is double f ? f.ToString("0") : "--")
        : null;

    private int Scale(int dip) => (int)Math.Round(dip * VisualTreeHelper.GetDpi(this).DpiScaleX);

    private async Task SampleAsync()
    {
        if (_sampling) return;
        _sampling = true;
        try
        {
            // Hardware every other tick (2 s, as before); FPS every tick.
            if (_lastMetrics == null || _tick++ % 2 == 0)
                _lastMetrics = await Task.Run(() => _hardware.GetCurrentMetrics());
            if (IsVisible) SetMetrics(_lastMetrics, FpsText());
        }
        catch { }
        finally { _sampling = false; }
    }
}
