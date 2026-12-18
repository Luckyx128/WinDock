using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using WinDock.Interop;
using WinDock.Models;
using WinDock.Services;
using WinDock.ViewModels;
using WinDock.Views;

namespace WinDock;

public partial class App : System.Windows.Application
{
    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "WinDock",
        "crash.log");

    public static void LogDiagnostic(string message)
    {
        try
        {
            string? dir = Path.GetDirectoryName(CrashLogPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}";
            File.AppendAllText(CrashLogPath, entry);
        }
        catch { }
    }

    private INativeTaskbarService? _nativeTaskbarService;
    private IAppBarService? _appBarService;
    private TaskbarWindow? _taskbarWindow;
    private DesktopWidgetsWindow? _widgetsWindow;
    private CustomizationWindow? _customizationWindow;
    private MainViewModel? _mainViewModel;
    private static System.Threading.Mutex? _singleInstanceMutex;
    private bool _isSecondaryInstance;

    /// <summary>
    /// "--render-snapshots &lt;folder&gt;": renders the settings and desktop widgets windows off-screen to PNGs and exits.
    /// No dock, no AppBar, no taskbar changes, no single-instance mutex, no settings writes, never activated, so it can
    /// run next to the user's WinDock (and a game in front) to check visuals.
    /// </summary>
    public static bool IsSnapshotMode { get; private set; }

    /// <summary>The shelf (temporary drop area), created at startup; null in snapshot mode.</summary>
    public static WinDock.Views.ShelfController? Shelf { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        int snapshotArg = Array.IndexOf(e.Args ?? Array.Empty<string>(), "--render-snapshots");
        if (snapshotArg >= 0 && snapshotArg + 1 < e.Args!.Length)
        {
            IsSnapshotMode = true;
            _isSecondaryInstance = true; // OnExit: skip save/restore paths
            string? ArgAfter(string name)
            {
                int i = Array.IndexOf(e.Args, name);
                return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;
            }
            Snapshots.SnapshotRenderer.Run(e.Args[snapshotArg + 1], e.Args.Contains("--edit-mode"), ArgAfter("--theme"), ArgAfter("--accent"), ArgAfter("--halftone"));
            return;
        }

        _singleInstanceMutex = new System.Threading.Mutex(true, "Global\\WinDock_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            // Another WinDock already owns the shell: exit without touching the taskbar/AppBar state.
            _isSecondaryInstance = true;
            Shutdown();
            return;
        }

        // Millisecond 0: Hide native Windows taskbar immediately so WinDock seamlessly takes its place
        _nativeTaskbarService = new NativeTaskbarService();
        try
        {
            _nativeTaskbarService.HideNativeTaskbar();
            LogDiagnostic("[OnStartup] HideNativeTaskbar called immediately at millisecond zero.");
        }
        catch (Exception ex)
        {
            LogDiagnostic($"[OnStartup] HideNativeTaskbar ex: {ex}");
        }

        // Always start WinDock with Windows (user preference): keep the HKCU Run entry pointing at this executable.
        // Runs off the UI thread so registry/file work never delays the first frame.
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                if (new StartupManagerService().EnsureRunAtLogon())
                {
                    LogDiagnostic("[OnStartup] Run-at-logon entry registered/updated.");
                }
            }
            catch (Exception ex)
            {
                LogDiagnostic($"[OnStartup] EnsureRunAtLogon ex: {ex}");
            }
        });

        LogDiagnostic("[OnStartup] WinDock starting up.");

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogDiagnostic($"[AppDomain.UnhandledException] IsTerminating={args.IsTerminating}: {args.ExceptionObject}");
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogDiagnostic($"[TaskScheduler.UnobservedTaskException] {args.Exception}");
            args.SetObserved();
        };

        DispatcherUnhandledException += (_, args) =>
        {
            LogDiagnostic($"[DispatcherUnhandledException] {args.Exception}");
            SafeRestoreTaskbar();
            args.Handled = true;
        };

        _appBarService = new AppBarService();

        var windowTracker = new WindowTrackerService();
        var hardwareMonitor = new HardwareMonitorService();
        var mediaService = new MediaIntegrationService();
        var steamService = new SteamIntegrationService();
        var aiUsageService = new AiUsageService();
        var discordService = new DiscordStatusService();
        var dockSettingsService = new DockSettingsService();
        var recycleBinService = new RecycleBinService();
        var weatherService = new WeatherService();
        var pomodoroService = new PomodoroService();
        LogDiagnostic("[OnStartup] Services created.");

        // Ensure native taskbar is always restored and customizations saved if process exits unexpectedly
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                _mainViewModel?.SaveAllCustomizationsToDisk();
            }
            catch { }
            SafeRestoreTaskbar();
        };

        SessionEnding += (_, args) =>
        {
            LogDiagnostic("[SessionEnding] Reason: " + args.ReasonSessionEnding);
            try
            {
                _mainViewModel?.SaveAllCustomizationsToDisk();
            }
            catch { }
            SafeRestoreTaskbar();
        };

        _mainViewModel = new MainViewModel(
            _appBarService,
            _nativeTaskbarService,
            windowTracker,
            hardwareMonitor,
            mediaService,
            steamService,
            aiUsageService,
            discordService,
            dockSettingsService,
            recycleBinService: recycleBinService,
            weatherService: weatherService,
            pomodoroService: pomodoroService);
        LogDiagnostic("[OnStartup] MainViewModel created.");

        var vm = _mainViewModel;
        Shelf = new ShelfController(() => vm.IsFullscreenActive);

        // Listen for user opening customization settings
        _mainViewModel.OpenCustomizationRequested += () => OnOpenCustomizationRequested(0);

        _widgetsWindow = new DesktopWidgetsWindow(_mainViewModel, _appBarService);
        LogDiagnostic("[OnStartup] DesktopWidgetsWindow created.");
        // Clean startup: desktop widgets window starts hidden if AreWidgetsVisible is false
        if (_mainViewModel.AreWidgetsVisible)
        {
            _widgetsWindow.Visibility = Visibility.Visible;
            _widgetsWindow.Opacity = 1.0;
            _widgetsWindow.Show();
            _widgetsWindow.RepositionForBarEdge(_mainViewModel.CurrentEdge, _mainViewModel.BarHeightDip);
            _widgetsWindow.PinToDesktopLayer();
            LogDiagnostic("[OnStartup] DesktopWidgetsWindow shown.");
        }

        _taskbarWindow = new TaskbarWindow(_mainViewModel, _appBarService, _widgetsWindow);
        // A normal close (taskkill without /F, Alt+F4, Windows closing the app) only sends WM_CLOSE to the windows.
        // With ShutdownMode=OnExplicitShutdown that left the process alive with the native taskbar hidden:
        // closing the dock now ends the app, which runs OnExit (restores the native taskbar).
        _taskbarWindow.Closed += (_, _) => { if (!_exitStarted) Shutdown(); };
        CreateCloseListener();
        SetupQuickSearch();
        SetupPerfOverlayHotkey();
        SetupGamePerfOverlay(hardwareMonitor);
        _mainViewModel.Updates.RestartRequested += () => Dispatcher.BeginInvoke(new Action(Shutdown));
        _mainViewModel.Updates.Start();
        LogDiagnostic("[OnStartup] TaskbarWindow created.");
        _taskbarWindow.Show();
        LogDiagnostic("[OnStartup] TaskbarWindow.Show() called.");

        if (e.Args != null && (e.Args.Contains("--settings") || e.Args.Contains("--open-settings")))
        {
            int targetTab = (e.Args.Contains("--desktop-tab") || e.Args.Contains("--tab-desktop")) ? 1 : 0;
            OnOpenCustomizationRequested(targetTab);
        }
    }

    private void OnOpenCustomizationRequested(int tabIndex = 0)
    {
        if (_mainViewModel == null) return;

        if (_customizationWindow == null || !_customizationWindow.IsLoaded)
        {
            _customizationWindow = new CustomizationWindow(_mainViewModel);
            _customizationWindow.Closed += (_, _) => _customizationWindow = null;
            _customizationWindow.Show();
            if (tabIndex > 0)
            {
                _customizationWindow.SelectTab(tabIndex);
            }
        }
        else
        {
            if (_customizationWindow.WindowState == WindowState.Minimized)
            {
                _customizationWindow.WindowState = WindowState.Normal;
            }
            if (tabIndex >= 0)
            {
                _customizationWindow.SelectTab(tabIndex);
            }
            _customizationWindow.Activate();
            _customizationWindow.Focus();
        }
    }

    private bool _exitStarted;
    private System.Windows.Interop.HwndSource? _closeListener;

    /// <summary>
    /// The dock and widget windows use ShowInTaskbar=False, so WPF parents them to hidden owner windows; a normal
    /// close (taskkill without /F, installers, Restart Manager) posts WM_CLOSE only to unowned top-level windows,
    /// i.e. to visible unowned top-level windows, and WinDock had none. This 0x0 off-screen unowned window receives that
    /// WM_CLOSE (and the session-end messages) and runs the normal exit path, which restores the native taskbar.
    /// </summary>
    private void CreateCloseListener()
    {
        // "Visible" but 0x0 and off-screen: a normal close (taskkill without /F) only targets visible windows.
        const int WS_POPUP = unchecked((int)0x80000000), WS_VISIBLE = 0x10000000;
        const int WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;
        var parameters = new System.Windows.Interop.HwndSourceParameters("WinDockCloseListener")
        {
            WindowStyle = WS_POPUP | WS_VISIBLE,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            PositionX = -32000,
            PositionY = -32000,
            Width = 0,
            Height = 0,
        };
        _closeListener = new System.Windows.Interop.HwndSource(parameters);
        _closeListener.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            const int WM_CLOSE = 0x0010, WM_ENDSESSION = 0x0016;
            if (msg == Win32Interop.WM_HOTKEY && wParam.ToInt32() == PerfOverlayHotkeyId)
            {
                handled = true;
                if (_mainViewModel != null) _mainViewModel.ShowGamePerfOverlay = !_mainViewModel.ShowGamePerfOverlay;
                return IntPtr.Zero;
            }
            if (msg == Win32Interop.WM_HOTKEY && wParam.ToInt32() == QuickSearchHotkeyId)
            {
                handled = true;
                ShowQuickSearch();
                return IntPtr.Zero;
            }
            if (msg == WM_CLOSE || (msg == WM_ENDSESSION && wParam != IntPtr.Zero))
            {
                LogDiagnostic(msg == WM_CLOSE ? "[CloseListener] WM_CLOSE: exiting." : "[CloseListener] WM_ENDSESSION: exiting.");
                handled = true;
                if (!_exitStarted)
                {
                    if (msg == WM_ENDSESSION)
                    {
                        // The session ends right after this returns: restore synchronously.
                        try { _mainViewModel?.SaveAllCustomizationsToDisk(); } catch { }
                        SafeRestoreTaskbar();
                    }
                    Dispatcher.BeginInvoke(new Action(Shutdown));
                }
            }
            return IntPtr.Zero;
        });
    }

    private GamePerfOverlayWindow? _gamePerfOverlay;

    /// <summary>In-game performance panel: shown while a fullscreen app is in front and the option is on.</summary>
    private void SetupGamePerfOverlay(IHardwareMonitorService hardware)
    {
        if (_mainViewModel == null) return;
        var vm = _mainViewModel;
        void Update()
        {
            bool show = vm.ShowGamePerfOverlay && vm.IsFullscreenActive;
            if (show)
            {
                _gamePerfOverlay ??= new GamePerfOverlayWindow(hardware);
                _gamePerfOverlay.ShowOverGame();
            }
            else
            {
                _gamePerfOverlay?.HideOverlay();
            }
        }
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainViewModel.ShowGamePerfOverlay) or nameof(MainViewModel.IsFullscreenActive))
                Dispatcher.BeginInvoke(new Action(Update));
        };
    }

    private const int PerfOverlayHotkeyId = 0x5150;
    private const uint VK_F = 0x46;
    private bool _perfOverlayHotkeyRegistered;

    /// <summary>
    /// Ctrl+Alt+F shows or hides the in-game performance panel (same setting as the switch in Settings). Held only while
    /// a fullscreen app is in front, so the keys stay free for other apps on the desktop.
    /// </summary>
    private void SetupPerfOverlayHotkey()
    {
        if (_mainViewModel == null) return;
        _mainViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.IsFullscreenActive))
                Dispatcher.BeginInvoke(new Action(UpdatePerfOverlayHotkey));
        };
        UpdatePerfOverlayHotkey();
    }

    private void UpdatePerfOverlayHotkey()
    {
        if (_closeListener == null || _mainViewModel == null) return;
        IntPtr hwnd = _closeListener.Handle;
        bool want = _mainViewModel.IsFullscreenActive;
        if (want == _perfOverlayHotkeyRegistered) return;
        if (want)
        {
            _perfOverlayHotkeyRegistered = Win32Interop.RegisterHotKey(hwnd, PerfOverlayHotkeyId,
                Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT | Win32Interop.MOD_NOREPEAT, VK_F);
            LogDiagnostic($"[PerfOverlay] hotkey Ctrl+Alt+F registered={_perfOverlayHotkeyRegistered}");
        }
        else
        {
            Win32Interop.UnregisterHotKey(hwnd, PerfOverlayHotkeyId);
            _perfOverlayHotkeyRegistered = false;
        }
    }

    private const int QuickSearchHotkeyId = 0x5157;
    private bool _quickSearchRegistered;
    private QuickSearchService? _quickSearchService;
    private QuickSearchWindow? _quickSearchWindow;

    /// <summary>
    /// Global shortcut for the quick search bar, on the close listener's HWND. Alt+Space, or Ctrl+Alt+Space when
    /// another app holds it. Released while a fullscreen app is in front, so games keep their keys.
    /// </summary>
    private void SetupQuickSearch()
    {
        if (_mainViewModel == null) return;
        _mainViewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(MainViewModel.QuickSearchEnabled) or nameof(MainViewModel.IsFullscreenActive))
                UpdateQuickSearchHotkey();
        };
        UpdateQuickSearchHotkey();
    }

    private void UpdateQuickSearchHotkey()
    {
        if (_closeListener == null || _mainViewModel == null) return;
        IntPtr hwnd = _closeListener.Handle;
        bool want = _mainViewModel.QuickSearchEnabled && !_mainViewModel.IsFullscreenActive;
        if (want == _quickSearchRegistered) return;
        if (!want)
        {
            Win32Interop.UnregisterHotKey(hwnd, QuickSearchHotkeyId);
            _quickSearchRegistered = false;
            return;
        }
        if (Win32Interop.RegisterHotKey(hwnd, QuickSearchHotkeyId, Win32Interop.MOD_ALT | Win32Interop.MOD_NOREPEAT, Win32Interop.VK_SPACE))
        {
            _mainViewModel.QuickSearchShortcut = "Alt+Espaço";
            _quickSearchRegistered = true;
        }
        else if (Win32Interop.RegisterHotKey(hwnd, QuickSearchHotkeyId,
                     Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT | Win32Interop.MOD_NOREPEAT, Win32Interop.VK_SPACE))
        {
            _mainViewModel.QuickSearchShortcut = "Ctrl+Alt+Espaço";
            _quickSearchRegistered = true;
        }
        LogDiagnostic($"[QuickSearch] hotkey registered={_quickSearchRegistered} ({_mainViewModel.QuickSearchShortcut})");
    }

    private void ShowQuickSearch()
    {
        if (_mainViewModel == null || _mainViewModel.IsFullscreenActive) return;
        _quickSearchService ??= new QuickSearchService();
        if (_quickSearchWindow == null)
        {
            _quickSearchWindow = new QuickSearchWindow(_quickSearchService);
            _quickSearchWindow.OpenSettingsRequested += tab => OnOpenCustomizationRequested(tab);
        }
        _quickSearchWindow.ShortcutText = _mainViewModel.QuickSearchShortcut;
        if (_quickSearchWindow.IsVisible && _quickSearchWindow.IsActive) { _quickSearchWindow.Hide(); return; }
        _quickSearchWindow.ShowSearch();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_isSecondaryInstance)
        {
            base.OnExit(e);
            return;
        }

        _exitStarted = true;
        LogDiagnostic("[OnExit] ExitCode: " + e.ApplicationExitCode);
        try
        {
            _mainViewModel?.SaveAllCustomizationsToDisk();
        }
        catch { }
        SafeRestoreTaskbar();

        // Safety net: the taskbar is restored; if a foreground thread, hook or timer still holds the process,
        // end it after 3s instead of leaving a zombie WinDock behind.
        int exitCode = e.ApplicationExitCode;
        new Thread(() =>
        {
            Thread.Sleep(3000);
            LogDiagnostic("[OnExit] Process still alive 3s after exit; forcing.");
            Environment.Exit(exitCode);
        }) { IsBackground = true, Name = "ExitWatchdog" }.Start();

        try { _mainViewModel?.Dispose(); } catch { }
        base.OnExit(e);
    }

    private void SafeRestoreTaskbar()
    {
        LogDiagnostic("[SafeRestoreTaskbar] Stack: " + Environment.StackTrace);
        try
        {
            if (_taskbarWindow != null && _appBarService != null)
            {
                _appBarService.UnregisterBar(_taskbarWindow);
            }
            _nativeTaskbarService?.ShowNativeTaskbar();
        }
        catch
        {
            // Ignore cleanup errors on exit
        }
    }
}
