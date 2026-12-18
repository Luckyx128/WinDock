global using System.Windows.Media;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WinDock.Interop;
using WinDock.Models;
using WinDock.Services;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Application = System.Windows.Application;

namespace WinDock.ViewModels;

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
    }

    public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => _execute(parameter);

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }
}

public interface IDockOrderableItem : INotifyPropertyChanged
{
    string DockOrderKey { get; }
    string Title { get; }
    bool IsWidget { get; }
    bool IsDragging { get; set; }
    ICommand MoveLeftCommand { get; }
    ICommand MoveRightCommand { get; }
}

public enum DockWidgetSize
{
    Size1x1 = 1,
    Size1x2 = 2,
    Size1x3 = 3
}

public sealed class DockWidgetItem : IDockOrderableItem, INotifyPropertyChanged
{
    private bool _isVisible;
    private DockWidgetSize _size;
    private bool _isDragging;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string IconKind { get; init; }
    public required string Description { get; init; }

    public string AppGroup { get; init; } = "Geral";
    public string AppIconKind { get; init; } = "puzzle";
    public string AppGroupDescription { get; init; } = string.Empty;
    public int AppGroupOrder { get; init; } = 99;

    public string DockOrderKey => $"widget:{Id}";
    public bool IsWidget => true;

    /// <summary>Title without the group prefix ("Steam: Jogos Recentes" → "Jogos Recentes"), for lists grouped by app.</summary>
    public string ShortTitle
    {
        get
        {
            int sep = Title.IndexOf(": ", StringComparison.Ordinal);
            return sep > 0 && sep < Title.Length - 2 ? Title[(sep + 2)..] : Title;
        }
    }

    public bool IsDragging
    {
        get => _isDragging;
        set
        {
            if (_isDragging != value)
            {
                _isDragging = value;
                OnPropertyChanged();
            }
        }
    }

    public ICommand MoveLeftCommand { get; set; } = new RelayCommand(() => { });
    public ICommand MoveRightCommand { get; set; } = new RelayCommand(() => { });

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible != value)
            {
                _isVisible = value;
                OnPropertyChanged();
            }
        }
    }

    public DockWidgetSize Size
    {
        get => _size;
        set
        {
            if (_size != value)
            {
                _size = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TargetWidth));
                OnPropertyChanged(nameof(IsSize1x1));
                OnPropertyChanged(nameof(IsSize1x2));
                OnPropertyChanged(nameof(IsSize1x3));
                OnPropertyChanged(nameof(SizeLabel));
            }
        }
    }

    public double TargetWidth => Size switch
    {
        DockWidgetSize.Size1x1 => 40.0,
        DockWidgetSize.Size1x2 => 82.0,
        DockWidgetSize.Size1x3 => 124.0,
        _ => 40.0
    };

    public bool IsSize1x1 => Size == DockWidgetSize.Size1x1;
    public bool IsSize1x2 => Size == DockWidgetSize.Size1x2;
    public bool IsSize1x3 => Size == DockWidgetSize.Size1x3;
    public string SizeLabel => Size switch
    {
        DockWidgetSize.Size1x1 => "1x1 (40px)",
        DockWidgetSize.Size1x2 => "1x2 (82px)",
        DockWidgetSize.Size1x3 => "1x3 (124px)",
        _ => "1x1"
    };

    public ICommand SetSize1x1Command { get; }
    public ICommand SetSize1x2Command { get; }
    public ICommand SetSize1x3Command { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DockWidgetItem()
    {
        SetSize1x1Command = new RelayCommand(() => Size = DockWidgetSize.Size1x1);
        SetSize1x2Command = new RelayCommand(() => Size = DockWidgetSize.Size1x2);
        SetSize1x3Command = new RelayCommand(() => Size = DockWidgetSize.Size1x3);
    }

    private void OnPropertyChanged([CallerMemberName] string? propName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}

public sealed class PinnedShortcutItem : INotifyPropertyChanged
{
    private bool _isPinned = true;
    private bool _isRunning;

    public string Id { get; init; } = Guid.NewGuid().ToString();
    public required string Name { get; init; }
    public required string TargetPath { get; init; }
    public string Arguments { get; init; } = string.Empty;
    public string IconKind { get; init; } = "app-window";
    public ImageSource? CustomIcon { get; set; }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned != value)
            {
                _isPinned = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (_isRunning != value)
            {
                _isRunning = value;
                OnPropertyChanged();
            }
        }
    }

    public ICommand LaunchCommand { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public PinnedShortcutItem(Action<PinnedShortcutItem> onLaunch)
    {
        LaunchCommand = new RelayCommand(() => onLaunch(this));
    }

    private void OnPropertyChanged([CallerMemberName] string? propName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}

/// <summary>
/// Unified 1x1 Dock App Item combining user-pinned apps and open windows into one item.
/// </summary>
public sealed class DockAppItem : IDockOrderableItem, INotifyPropertyChanged
{
    private string _title = string.Empty;
    private string? _executablePath;
    private string _processName = string.Empty;
    private IntPtr _windowHandle = IntPtr.Zero;
    private bool _isOpen;
    private bool _isFocused;
    private bool _isMinimized;
    private bool _isPinned;
    private string? _shortcutId;
    private ImageSource? _icon;
    private bool _isDragging;

    public string DockOrderKey => MainViewModel.GetDockAppKey(this);
    public bool IsWidget => false;

    public string Title
    {
        get => _title;
        set
        {
            if (_title != value)
            {
                _title = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AppDisplayName));
            }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> s_fileDescriptions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The app's name for lists (Settings): the window title is often a document or channel
    /// ("#geral | Casa - Discord"), so the exe's description is preferred; Store apps and browser PWAs keep the title.
    /// </summary>
    public string AppDisplayName
    {
        get
        {
            string title = _title ?? string.Empty;
            bool looksLikeDocument = title.Contains(" - ") || title.Contains(" | ") || title.Contains(" — ");
            string? path = _executablePath;
            // Browsers host PWAs, whose window title is the app name: keep the title for them.
            string exe = string.IsNullOrEmpty(path) ? string.Empty : Path.GetFileName(path);
            bool isBrowser = exe.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase) || exe.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase);
            if (isBrowser && !looksLikeDocument && title.Length > 0) return title;
            if (!string.IsNullOrEmpty(path)
                && path.IndexOf("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) < 0
                && path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) < 0)
            {
                string desc = s_fileDescriptions.GetOrAdd(path, p =>
                {
                    try { return System.Diagnostics.FileVersionInfo.GetVersionInfo(p).FileDescription?.Trim() ?? string.Empty; }
                    catch { return string.Empty; }
                });
                if (desc.Length > 0) return desc;
            }
            if (!looksLikeDocument && title.Length > 0) return title;
            if (looksLikeDocument)
            {
                var parts = title.Split(new[] { " - ", " | ", " — " }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0) return parts[^1].Trim();
            }
            return title.Length > 0 ? title : _processName;
        }
    }

    public string? ExecutablePath
    {
        get => _executablePath;
        set
        {
            if (_executablePath != value)
            {
                _executablePath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AppDisplayName));
            }
        }
    }

    public string ProcessName
    {
        get => _processName;
        set
        {
            if (_processName != value)
            {
                _processName = value;
                OnPropertyChanged();
            }
        }
    }

    public IntPtr WindowHandle
    {
        get => _windowHandle;
        set
        {
            if (_windowHandle != value)
            {
                _windowHandle = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasOpenWindow));
            }
        }
    }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen != value)
            {
                _isOpen = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasOpenWindow));
                if (value) IsLaunching = false;
            }
        }
    }

    public bool HasOpenWindow => IsOpen && WindowHandle != IntPtr.Zero;

    /// <summary>Exactly one open window: shows the single "Fechar janela" menu entry instead of "Fechar todas".</summary>
    public bool HasSingleWindow => HasOpenWindow && !HasMultipleWindows;

    public bool IsFocused
    {
        get => _isFocused;
        set
        {
            if (_isFocused != value)
            {
                _isFocused = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsMinimized
    {
        get => _isMinimized;
        set
        {
            if (_isMinimized != value)
            {
                _isMinimized = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned != value)
            {
                _isPinned = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(PinMenuText));
            }
        }
    }

    public string? ShortcutId
    {
        get => _shortcutId;
        set
        {
            if (_shortcutId != value)
            {
                _shortcutId = value;
                OnPropertyChanged();
            }
        }
    }

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (_icon != value)
            {
                _icon = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasIcon));
            }
        }
    }

    public bool HasIcon => Icon != null;

    private bool _isLaunching;
    private System.Windows.Threading.DispatcherTimer? _launchTimeout;
    /// <summary>Clicked to open and no window yet: the icon bounces (until a window appears, 8 s at most).</summary>
    public bool IsLaunching
    {
        get => _isLaunching;
        set
        {
            if (_isLaunching == value) return;
            _isLaunching = value;
            OnPropertyChanged();
            _launchTimeout?.Stop();
            if (value)
            {
                _launchTimeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                _launchTimeout.Tick += (_, _) => IsLaunching = false;
                _launchTimeout.Start();
            }
        }
    }

    private bool _isDropTarget;
    /// <summary>A file drag is over this icon and the icon can take it (highlight).</summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        set { if (_isDropTarget != value) { _isDropTarget = value; OnPropertyChanged(); } }
    }

    public bool IsDragging
    {
        get => _isDragging;
        set
        {
            if (_isDragging != value)
            {
                _isDragging = value;
                OnPropertyChanged();
            }
        }
    }

    public string PinMenuText => IsPinned ? "Desafixar da Dock" : "Fixar na Dock";

    public ObservableCollection<AppWindowInfo> OpenWindows { get; } = new();
    public int WindowCount => OpenWindows.Count;
    public bool HasMultipleWindows => WindowCount > 1;
    public string MultiWindowBadge => WindowCount > 1 ? WindowCount.ToString() : string.Empty;

    public ICommand ClickCommand { get; }
    public ICommand TogglePinCommand { get; }
    public ICommand MoveLeftCommand { get; }
    public ICommand MoveRightCommand { get; }
    public ICommand CloseAllWindowsCommand { get; }
    public ICommand MinimizeAllWindowsCommand { get; }
    public ICommand ActivateSpecificWindowCommand { get; }
    public ICommand LaunchNewInstanceCommand { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DockAppItem(
        Action<DockAppItem> onClick,
        Action<DockAppItem> onTogglePin,
        Action<DockAppItem>? onMoveLeft = null,
        Action<DockAppItem>? onMoveRight = null,
        Action<IntPtr>? onActivateWindow = null,
        Action<IntPtr>? onMinimizeWindow = null)
    {
        ClickCommand = new RelayCommand(() => onClick(this));
        TogglePinCommand = new RelayCommand(() => onTogglePin(this));
        MoveLeftCommand = new RelayCommand(() => onMoveLeft?.Invoke(this));
        MoveRightCommand = new RelayCommand(() => onMoveRight?.Invoke(this));

        CloseAllWindowsCommand = new RelayCommand(() =>
        {
            if (OpenWindows.Count > 0)
            {
                foreach (var win in OpenWindows.ToList())
                {
                    Win32Interop.PostMessage(win.Handle, Win32Interop.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
            }
            else if (WindowHandle != IntPtr.Zero)
            {
                Win32Interop.PostMessage(WindowHandle, Win32Interop.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
        });

        MinimizeAllWindowsCommand = new RelayCommand(() =>
        {
            if (OpenWindows.Count > 0)
            {
                foreach (var win in OpenWindows.ToList())
                {
                    if (onMinimizeWindow != null)
                    {
                        onMinimizeWindow(win.Handle);
                    }
                    else
                    {
                        Win32Interop.ShowWindow(win.Handle, Win32Interop.SW_MINIMIZE);
                    }
                }
            }
            else if (WindowHandle != IntPtr.Zero)
            {
                if (onMinimizeWindow != null)
                {
                    onMinimizeWindow(WindowHandle);
                }
                else
                {
                    Win32Interop.ShowWindow(WindowHandle, Win32Interop.SW_MINIMIZE);
                }
            }
        });

        ActivateSpecificWindowCommand = new RelayCommand(param =>
        {
            IntPtr targetHwnd = IntPtr.Zero;
            if (param is AppWindowInfo win) targetHwnd = win.Handle;
            else if (param is IntPtr ptr) targetHwnd = ptr;
            if (targetHwnd != IntPtr.Zero)
            {
                if (onActivateWindow != null)
                {
                    onActivateWindow(targetHwnd);
                }
                else
                {
                    Win32Interop.SetForegroundWindow(targetHwnd);
                }
            }
        });

        LaunchNewInstanceCommand = new RelayCommand(() =>
        {
            if (!string.IsNullOrWhiteSpace(ExecutablePath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(ExecutablePath) { UseShellExecute = true });
                    return;
                }
                catch { }
            }
            if (!string.IsNullOrWhiteSpace(ProcessName))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(ProcessName) { UseShellExecute = true });
                }
                catch { }
            }
        });

        OpenWindows.CollectionChanged += (_, _) => NotifyWindowPropertiesChanged();
    }

    public void NotifyWindowPropertiesChanged()
    {
        OnPropertyChanged(nameof(WindowCount));
        OnPropertyChanged(nameof(HasMultipleWindows));
        OnPropertyChanged(nameof(MultiWindowBadge));
        OnPropertyChanged(nameof(HasOpenWindow));
        OnPropertyChanged(nameof(HasSingleWindow));
        OnPropertyChanged(nameof(IsOpen));
    }

    private void OnPropertyChanged([CallerMemberName] string? propName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}

/// <summary>
/// Helper item for 1-click pinning of currently open applications in CustomizationWindow.
/// </summary>
public sealed class OpenAppPinItem : INotifyPropertyChanged
{
    private bool _isPinned;

    public required AppWindowInfo WindowInfo { get; init; }
    public required string? ExecutablePath { get; init; }

    public string Title => WindowInfo.Title;
    public string ProcessName => WindowInfo.ProcessName;
    public ImageSource? Icon => WindowInfo.Icon;

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (_isPinned != value)
            {
                _isPinned = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ButtonText));
            }
        }
    }

    public string ButtonText => IsPinned ? "Fixado (Desafixar)" : "Fixar na Dock";

    public ICommand TogglePinCommand { get; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public OpenAppPinItem(Action<OpenAppPinItem> onTogglePin)
    {
        TogglePinCommand = new RelayCommand(() => onTogglePin(this));
    }

    private void OnPropertyChanged([CallerMemberName] string? propName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
    }
}

public sealed class ThemePreset : System.ComponentModel.INotifyPropertyChanged
{
    private bool _isActive;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    /// <summary>True for the theme in use; the settings page marks it.</summary>
    public bool IsActive { get => _isActive; set { if (_isActive != value) { _isActive = value; PropertyChanged?.Invoke(this, new(nameof(IsActive))); } } }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required Color BarBackgroundColor { get; init; }
    public required Color BarBorderColor { get; init; }
    public required Color PillBackgroundColor { get; init; }
    public required Color PillHoverColor { get; init; }
    public required Color PillActiveColor { get; init; }
    public required Color WindowBackgroundColor { get; init; }
    public required Color WindowCardColor { get; init; }
    public required Color WindowBorderColor { get; init; }
    public required Color DefaultAccent { get; init; }
    /// <summary>Light theme: dark text, black-alpha strokes, and an accent darkened to AA contrast on white.</summary>
    public bool IsLight { get; init; }

    public SolidColorBrush BarBackgroundBrush => new(BarBackgroundColor);
    public SolidColorBrush BarBorderBrush => new(BarBorderColor);
    public SolidColorBrush PillBackgroundBrush => new(PillBackgroundColor);
    public SolidColorBrush WindowBackgroundBrush => new(WindowBackgroundColor);
    public SolidColorBrush WindowCardBrush => new(WindowCardColor);
    public SolidColorBrush DefaultAccentBrush => new(DefaultAccent);
    public string DefaultAccentHex => $"#{DefaultAccent.R:X2}{DefaultAccent.G:X2}{DefaultAccent.B:X2}";
}

public sealed class AccentColorOption
{
    public required string Name { get; init; }
    public required Color Color { get; init; }
    public SolidColorBrush Brush => new(Color);
    public string ColorHex => $"#{Color.R:X2}{Color.G:X2}{Color.B:X2}";
}

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    // Short-lived negative cache: paths whose icon could not be extracted are retried after IconMissRetryMs,
    // so a closed/unresolved app does not re-run shell, .lnk and PWA lookups on every refresh tick.
    private static readonly Dictionary<string, long> IconMissTicks = new(StringComparer.OrdinalIgnoreCase);
    private const long IconMissRetryMs = 30_000;
    private static readonly Dictionary<IntPtr, string?> ExePathCache = new();

    private readonly IAppBarService _appBarService;
    private readonly INativeTaskbarService _nativeTaskbarService;
    private readonly IWindowTrackerService _windowTrackerService;
    private readonly IHardwareMonitorService _hardwareMonitorService;
    private readonly IMediaIntegrationService _mediaIntegrationService;
    private readonly ISteamIntegrationService _steamIntegrationService;
    private readonly IAiUsageService _aiUsageService;
    private readonly IDiscordStatusService _discordStatusService;
    private readonly IDockSettingsService _dockSettingsService;
    private readonly ISystemStatusService _systemStatusService;
    private readonly IRecycleBinService _recycleBinService;
    private readonly IWeatherService _weatherService;
    private readonly IPomodoroService _pomodoroService;

    private readonly DispatcherTimer _fastTimer;
    private readonly DispatcherTimer _telemetryTimer;
    private readonly List<string> _customDockOrderKeys = new();
    private bool _isRefreshingTelemetry;
    private bool _isDisposed;
    private bool _isLoadingCustomizations;

    public const double MinBarHeight = 36.0;
    public const double MaxBarHeight = 80.0;
    public const double DefaultBarHeight = 48.0;

    private IntPtr _excludeWindowHandle;
    private BarEdge _currentEdge = BarEdge.Bottom;
    private double _barHeightDip = DefaultBarHeight;
    private bool _isBarTransparent;
    private bool _areWidgetsVisible = false; // Default clean: widgets OFF on startup
    private bool _isDockWidgetsGalleryView = true;
    private bool _isFullscreenActive = false;
    private bool _showStartButton = true;
    private bool _showSystemTrayCluster = true;
    private bool _showTrayClock = true;
    private bool _showRecycleBin = true;
    private bool _showDownloads = true;
    private bool _showShelf = true;
    private bool _autoGameMode = true;
    private bool _quickSearchEnabled = true;
    private bool _showGamePerfOverlay;
    private bool _autoCheckUpdates = true;
    private bool _autoAccentFromWallpaper;
    private bool _nightThemeEnabled;
    private string _nightThemeId = "grafite";
    private int _nightStartHour = 19, _dayStartHour = 7;
    private DispatcherTimer? _autoThemeTimer;
    private string? _wallpaperKey;
    private Color? _wallpaperAccent;
    private string _lastAutoThemeKey = string.Empty;
    private SystemTrayStatus _systemTrayStatus = new();
    private RecycleBinStatus _recycleBinStatus = new();
    private WeatherStatus _weatherStatus = new();
    private PomodoroStatus _pomodoroStatus = new();

    private string _calendarDayOfWeekShort = string.Empty;
    private string _calendarDayNumber = string.Empty;
    private string _calendarMonthShort = string.Empty;
    private string _calendarHeaderMonthYear = string.Empty;
    private string _calendarFullDateText = string.Empty;

    private bool _showDesktopHardwareWidget = true;
    private bool _showDesktopMediaWidget = true;
    private bool _showDesktopSteamWidget = true;
    private bool _showDesktopDiscordWidget = true;
    private bool _showDesktopAiWidget = true;
    private bool _showDesktopCalendarWidget = true;
    private bool _showDesktopWeatherWidget = true;
    private HalftoneWidgetViewModel? _halftone;
    public HalftoneWidgetViewModel Halftone => _halftone ??= CreateHalftone();

    private HalftoneWidgetViewModel CreateHalftone()
    {
        var vm = new HalftoneWidgetViewModel(SaveAllCustomizationsToDisk);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(HalftoneWidgetViewModel.IsVisible) or "") OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
        };
        return vm;
    }
    private bool _showDesktopPomodoroWidget = true;
    private double _desktopWidgetsWidthDip = 380.0;
    private bool _isDesktopWidgetEditMode = false;

    private double _desktopHardwareX = 1500.0;
    private double _desktopHardwareY = 30.0;
    private double _desktopHardwareWidth = 380.0;

    private double _desktopMediaX = 1500.0;
    private double _desktopMediaY = 290.0;
    private double _desktopMediaWidth = 380.0;

    private double _desktopSteamX = 30.0;
    private double _desktopSteamY = 30.0;
    private double _desktopSteamWidth = 680.0;

    private double _desktopDiscordX = 1500.0;
    private double _desktopDiscordY = 490.0;
    private double _desktopDiscordWidth = 380.0;

    private double _desktopAiX = 1500.0;
    private double _desktopAiY = 620.0;
    private double _desktopAiWidth = 380.0;

    private double _desktopCalendarX = 1500.0;
    private double _desktopCalendarY = 420.0;
    private double _desktopCalendarWidth = 380.0;

    private double _desktopWeatherX = 1500.0;
    private double _desktopWeatherY = 560.0;
    private double _desktopWeatherWidth = 380.0;

    private double _desktopPomodoroX = 1500.0;
    private double _desktopPomodoroY = 700.0;
    private double _desktopPomodoroWidth = 380.0;

    private string _currentTimeText = DateTime.Now.ToString("HH:mm");
    private string _currentSecondsText = DateTime.Now.ToString("ss");
    private string _currentDateText = DateTime.Now.ToString("ddd, dd MMM");
    private string _greetingText = GetGreeting();

    private HardwareMetrics _hardware = new();
    private MediaInfo _currentMedia = new();
    private SteamStatus _steamStatus = new();
    private SteamGameInfo? _selectedSteamGame;
    private AiUsageSnapshot _aiUsage = new();
    private DiscordStatus _discordStatus = new();

    private ThemePreset _currentTheme;
    private AccentColorOption _currentAccent;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? EdgeChanged;
    public event EventHandler? WidgetsVisibilityChanged;
    public event EventHandler<bool>? FullscreenStateChanged;

    /// <summary>
    /// Raised when the desktop (Progman/WorkerW) becomes the foreground window: "show desktop" (dock button or Win+D)
    /// or a click on the wallpaper. Windows 11 raises the desktop above normal windows, so the dock re-asserts topmost.
    /// </summary>
    public event EventHandler? DesktopActivated;

    /// <summary>
    /// Raised when the desktop stops being the foreground window (windows restored or another app activated):
    /// the desktop widgets, raised together with the desktop, are sent back to the bottom layer.
    /// </summary>
    public event EventHandler? DesktopDeactivated;
    private bool _wasDesktopForeground;
    private string? _lastLaunchedPath;
    private IntPtr _lastExternalForeground;
    private IntPtr _foregroundHook;
    private Win32Interop.WinEventDelegate? _foregroundHookProc;

    private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd != IntPtr.Zero && idObject == 0)
        {
            _lastExternalForeground = hwnd;
        }
    }

    /// <summary>
    /// The app window that was in front when the dock was clicked: the real foreground window, unless it is
    /// WinDock itself (the click activated the dock), in which case the last foreground window of another app.
    /// </summary>
    private IntPtr GetForegroundAppWindow()
    {
        IntPtr fg = Win32Interop.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            Win32Interop.GetWindowThreadProcessId(fg, out uint pid);
            if (pid != (uint)Environment.ProcessId) return fg;
        }
        return _lastExternalForeground;
    }
    private long _lastLaunchTicks;
    public event Action? OpenCustomizationRequested;

    /// <summary>
    /// Unified interleaved dock strip containing apps and visible modular widgets in customizable order.
    /// </summary>
    public ObservableCollection<IDockOrderableItem> DockStripItems { get; } = new();

    /// <summary>
    /// Unified Dock collection containing both open apps and user-pinned apps as 1x1 (40x40) items.
    /// </summary>
    public ObservableCollection<DockAppItem> DockApps { get; } = new();

    /// <summary>
    /// Open windows list (also bound in CustomizationWindow for 1-click pinning).
    /// </summary>
    public ObservableCollection<AppWindowInfo> OpenWindows { get; } = new();

    /// <summary>
    /// Items exposed for 1-click pinning in CustomizationWindow.
    /// </summary>
    public ObservableCollection<OpenAppPinItem> OpenAppsForPinning { get; } = new();

    public ObservableCollection<PinnedShortcutItem> PinnedShortcuts { get; } = new();
    public ObservableCollection<DockWidgetItem> DockWidgets { get; } = new();

    /// <summary>
    /// Requirement (Sprint 11-A): Grouped dock widgets by App/Category with real-time filtering.
    /// </summary>
    public ICollectionView GroupedDockWidgets { get; }
    public ICollectionView AllGroupedDockWidgets { get; }

    private string _selectedWidgetGroupFilter = "Todos";
    public string SelectedWidgetGroupFilter
    {
        get => _selectedWidgetGroupFilter;
        set
        {
            if (_selectedWidgetGroupFilter != value)
            {
                _selectedWidgetGroupFilter = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsFilterAll));
                OnPropertyChanged(nameof(IsFilterSteam));
                OnPropertyChanged(nameof(IsFilterDiscord));
                OnPropertyChanged(nameof(IsFilterMedia));
                OnPropertyChanged(nameof(IsFilterSystem));
                GroupedDockWidgets.Refresh();
            }
        }
    }

    public bool IsFilterAll => string.Equals(_selectedWidgetGroupFilter, "Todos", StringComparison.OrdinalIgnoreCase);
    public bool IsFilterSteam => string.Equals(_selectedWidgetGroupFilter, "Steam", StringComparison.OrdinalIgnoreCase);
    public bool IsFilterDiscord => string.Equals(_selectedWidgetGroupFilter, "Discord", StringComparison.OrdinalIgnoreCase);
    public bool IsFilterMedia => string.Equals(_selectedWidgetGroupFilter, "Mídia & YouTube", StringComparison.OrdinalIgnoreCase);
    public bool IsFilterSystem => string.Equals(_selectedWidgetGroupFilter, "Sistema & Hardware", StringComparison.OrdinalIgnoreCase);

    public int TotalWidgetsCount => DockWidgets.Count;
    public int SteamWidgetsCount => DockWidgets.Count(w => w.AppGroup == "Steam");
    public int DiscordWidgetsCount => DockWidgets.Count(w => w.AppGroup == "Discord");
    public int MediaWidgetsCount => DockWidgets.Count(w => w.AppGroup == "Mídia & YouTube");
    public int SystemWidgetsCount => DockWidgets.Count(w => w.AppGroup == "Sistema & Hardware");
    public int ProductivityWidgetsCount => DockWidgets.Count(w => w.AppGroup == "Produtividade");
    public int ActiveWidgetsCount => DockWidgets.Count(w => w.IsVisible);
    public int DesktopActiveWidgetsCount =>
        (ShowDesktopHardwareWidget ? 1 : 0) +
        (ShowDesktopMediaWidget ? 1 : 0) +
        (ShowDesktopSteamWidget ? 1 : 0) +
        (ShowDesktopDiscordWidget ? 1 : 0) +
        (ShowDesktopAiWidget ? 1 : 0) +
        (ShowDesktopCalendarWidget ? 1 : 0) +
        (ShowDesktopWeatherWidget ? 1 : 0) +
        (ShowDesktopPomodoroWidget ? 1 : 0) +
        (Halftone.IsVisible ? 1 : 0);
    public int DesktopTotalWidgetsCount => 9;

    public ICommand SetWidgetFilterCommand { get; }
    public ObservableCollection<ThemePreset> AvailableThemes { get; } = new();
    public ObservableCollection<AccentColorOption> AvailableAccents { get; } = new();
    public ObservableCollection<SteamGameInfo> InstalledGames { get; } = new();
    public ObservableCollection<AiProviderUsage> AiProviders { get; } = new();

    public ICommand WindowClickCommand { get; }
    public ICommand DockAppClickCommand { get; }
    public ICommand TogglePinAppCommand { get; }
    public ICommand PinOpenWindowCommand { get; }
    public ICommand MoveDockAppLeftCommand { get; }
    public ICommand MoveDockAppRightCommand { get; }
    public ICommand MoveDockItemLeftCommand { get; }
    public ICommand MoveDockItemRightCommand { get; }

    public ICommand PlayPauseCommand { get; }
    public ICommand NextTrackCommand { get; }
    public ICommand PreviousTrackCommand { get; }
    public ICommand OpenYouTubeCommand { get; }
    public ICommand LaunchSteamGameCommand { get; }
    public ICommand LaunchSelectedSteamGameCommand { get; }
    public ICommand OpenSteamCommand { get; }
    public ICommand LaunchLastPlayedSteamGameCommand { get; }
    public ICommand LaunchRecentSteamGame1Command { get; }
    public ICommand LaunchRecentSteamGame2Command { get; }
    public ICommand LaunchRecentSteamGame3Command { get; }
    public ICommand OpenSteamDownloadsCommand { get; }
    public ICommand OpenSteamGamesCommand { get; }
    public ICommand OpenSteamFriendsCommand { get; }
    public ICommand OpenSteamScreenshotsCommand { get; }
    public ICommand OpenSteamStorageCommand { get; }
    public ICommand FocusDiscordCommand { get; }
    public ICommand ToggleDiscordMuteCommand { get; }
    public ICommand ToggleDiscordDeafenCommand { get; }
    public ICommand DisconnectDiscordVoiceCommand { get; }
    public ICommand OpenDiscordDMsCommand { get; }
    public ICommand OpenDiscordSettingsCommand { get; }
    public ICommand ToggleNativeTaskbarCommand { get; }
    public ICommand ToggleBarEdgeCommand { get; }
    public ICommand ToggleWidgetsCommand { get; }
    public ICommand RefreshAllCommand { get; }
    public ICommand ExitAppCommand { get; }
    public ICommand OpenCustomizationCommand { get; }
    public ICommand OpenStartMenuCommand { get; }
    public ICommand OpenWinXMenuCommand { get; }
    public ICommand ShowDesktopCommand { get; }
    public ICommand OpenQuickSettingsCommand { get; }
    public ICommand OpenNotificationsCommand { get; }
    public ICommand OpenVolumeMixerCommand { get; }
    public ICommand OpenNetworkSettingsCommand { get; }
    public ICommand ToggleStartButtonCommand { get; }
    public ICommand ToggleSystemTrayClusterCommand { get; }
    public ICommand OpenTrayOverflowCommand { get; }

    public ICommand AddCustomShortcutCommand { get; }
    public ICommand RemoveShortcutCommand { get; }
    public ICommand MoveShortcutUpCommand { get; }
    public ICommand MoveShortcutDownCommand { get; }
    public ICommand MoveWidgetUpCommand { get; }
    public ICommand MoveWidgetDownCommand { get; }
    public ICommand ApplyThemeCommand { get; }
    public ICommand ApplyAccentCommand { get; }
    public ICommand ToggleBarTransparencyCommand { get; }
    public ICommand SetBarHeightCommand { get; }
    public ICommand ToggleDesktopWidgetEditModeCommand { get; }
    public ICommand IncreaseDesktopWidgetsWidthCommand { get; }
    public ICommand DecreaseDesktopWidgetsWidthCommand { get; }
    public ICommand ResetDesktopWidgetsLayoutCommand { get; }

    public ICommand EmptyRecycleBinCommand { get; }
    public ICommand OpenRecycleBinCommand { get; }
    public ICommand OpenDownloadsCommand { get; }
    public ICommand RefreshWeatherCommand { get; }
    public ICommand ToggleDesktopCalendarWidgetCommand { get; }
    public ICommand ToggleDesktopWeatherWidgetCommand { get; }
    public ICommand ToggleDesktopPomodoroWidgetCommand { get; }
    public ICommand PomodoroToggleCommand { get; }
    public ICommand PomodoroResetCommand { get; }
    public ICommand PomodoroSkipCommand { get; }
    public ICommand PomodoroSetModeCommand { get; }
    public ICommand ToggleDockWidgetsViewModeCommand { get; }
    public ICommand SetDockWidgetsGalleryViewCommand { get; }
    public ICommand SetDockWidgetsListViewCommand { get; }

    public MainViewModel(
        IAppBarService appBarService,
        INativeTaskbarService nativeTaskbarService,
        IWindowTrackerService windowTrackerService,
        IHardwareMonitorService hardwareMonitorService,
        IMediaIntegrationService mediaIntegrationService,
        ISteamIntegrationService steamIntegrationService,
        IAiUsageService aiUsageService,
        IDiscordStatusService discordStatusService,
        IDockSettingsService? dockSettingsService = null,
        ISystemStatusService? systemStatusService = null,
        IRecycleBinService? recycleBinService = null,
        IWeatherService? weatherService = null,
        IPomodoroService? pomodoroService = null)
    {
        _appBarService = appBarService;
        _nativeTaskbarService = nativeTaskbarService;
        _windowTrackerService = windowTrackerService;
        _hardwareMonitorService = hardwareMonitorService;
        _mediaIntegrationService = mediaIntegrationService;
        _steamIntegrationService = steamIntegrationService;
        _aiUsageService = aiUsageService;
        _discordStatusService = discordStatusService;
        _dockSettingsService = dockSettingsService ?? new DockSettingsService();
        _systemStatusService = systemStatusService ?? new SystemStatusService();
        _recycleBinService = recycleBinService ?? new RecycleBinService();
        _weatherService = weatherService ?? new WeatherService();
        _pomodoroService = pomodoroService ?? new PomodoroService();

        try
        {
            _systemTrayStatus = _systemStatusService.GetSystemTrayStatus();
        }
        catch
        {
            _systemTrayStatus = new SystemTrayStatus();
        }

        try
        {
            _recycleBinStatus = _recycleBinService.GetStatus();
        }
        catch
        {
            _recycleBinStatus = new RecycleBinStatus();
        }

        try
        {
            _weatherStatus = _weatherService.GetStatus();
        }
        catch
        {
            _weatherStatus = new WeatherStatus();
        }

        try
        {
            _pomodoroStatus = _pomodoroService.GetStatus();
        }
        catch
        {
            _pomodoroStatus = new PomodoroStatus();
        }

        _recycleBinService.StatusChanged += (_, status) =>
        {
            Application.Current?.Dispatcher?.InvokeAsync(() =>
            {
                RecycleBinStatus = status;
            });
        };

        _weatherService.WeatherUpdated += (_, status) =>
        {
            Application.Current?.Dispatcher?.InvokeAsync(() =>
            {
                Weather = status;
            });
        };

        _pomodoroService.StatusChanged += (_, status) =>
        {
            Application.Current?.Dispatcher?.InvokeAsync(() =>
            {
                Pomodoro = status;
            });
        };

        // Base Commands
        WindowClickCommand = new RelayCommand(ExecuteWindowClick);
        DockAppClickCommand = new RelayCommand(param =>
        {
            if (param is DockAppItem item) ExecuteDockAppClick(item);
        });
        TogglePinAppCommand = new RelayCommand(param =>
        {
            if (param is DockAppItem item) TogglePinApp(item);
        });
        PinOpenWindowCommand = new RelayCommand(param =>
        {
            if (param is AppWindowInfo win) PinOpenWindow(win);
            else if (param is OpenAppPinItem pinItem) TogglePinOpenAppItem(pinItem);
        });
        MoveDockAppLeftCommand = new RelayCommand(param =>
        {
            if (param is DockAppItem item) MoveDockAppLeft(item);
            else if (param is IDockOrderableItem orderable) MoveDockItemLeft(orderable);
        });
        MoveDockAppRightCommand = new RelayCommand(param =>
        {
            if (param is DockAppItem item) MoveDockAppRight(item);
            else if (param is IDockOrderableItem orderable) MoveDockItemRight(orderable);
        });
        MoveDockItemLeftCommand = new RelayCommand(param =>
        {
            if (param is IDockOrderableItem item) MoveDockItemLeft(item);
        });
        MoveDockItemRightCommand = new RelayCommand(param =>
        {
            if (param is IDockOrderableItem item) MoveDockItemRight(item);
        });

        PlayPauseCommand = new RelayCommand(ExecutePlayPause);
        NextTrackCommand = new RelayCommand(ExecuteNextTrack);
        PreviousTrackCommand = new RelayCommand(ExecutePreviousTrack);
        OpenYouTubeCommand = new RelayCommand(ExecuteOpenYouTube);
        LaunchSteamGameCommand = new RelayCommand(ExecuteLaunchSteamGame);
        LaunchSelectedSteamGameCommand = new RelayCommand(ExecuteLaunchSelectedSteamGame);
        OpenSteamCommand = new RelayCommand(() => SafeInvoke(_steamIntegrationService.OpenSteam));
        LaunchLastPlayedSteamGameCommand = new RelayCommand(ExecuteLaunchLastPlayedSteamGame);
        LaunchRecentSteamGame1Command = new RelayCommand(() => ExecuteLaunchRecentSteamGame(0));
        LaunchRecentSteamGame2Command = new RelayCommand(() => ExecuteLaunchRecentSteamGame(1));
        LaunchRecentSteamGame3Command = new RelayCommand(() => ExecuteLaunchRecentSteamGame(2));
        OpenSteamDownloadsCommand = new RelayCommand(() => ExecuteOpenSteamProtocol("steam://open/downloads"));
        OpenSteamGamesCommand = new RelayCommand(() => ExecuteOpenSteamProtocol("steam://open/games"));
        OpenSteamFriendsCommand = new RelayCommand(() => ExecuteOpenSteamProtocol("steam://open/friends"));
        OpenSteamScreenshotsCommand = new RelayCommand(() => ExecuteOpenSteamProtocol("steam://open/screenshots"));
        OpenSteamStorageCommand = new RelayCommand(() => ExecuteOpenSteamProtocol("steam://open/storage"));
        FocusDiscordCommand = new RelayCommand(() => SafeInvoke(_discordStatusService.FocusOrLaunchDiscord));
        ToggleDiscordMuteCommand = new RelayCommand(() => SafeInvoke(_discordStatusService.ToggleMute));
        ToggleDiscordDeafenCommand = new RelayCommand(() => SafeInvoke(_discordStatusService.ToggleDeafen));
        DisconnectDiscordVoiceCommand = new RelayCommand(() => SafeInvoke(_discordStatusService.DisconnectVoice));
        OpenDiscordDMsCommand = new RelayCommand(() => SafeInvoke(_discordStatusService.OpenDMs));
        OpenDiscordSettingsCommand = new RelayCommand(() => SafeInvoke(_discordStatusService.OpenSettings));
        ToggleNativeTaskbarCommand = new RelayCommand(ExecuteToggleNativeTaskbar);
        ToggleBarEdgeCommand = new RelayCommand(ExecuteToggleBarEdge);
        ToggleWidgetsCommand = new RelayCommand(ExecuteToggleWidgets);
        RefreshAllCommand = new RelayCommand(() => _ = RefreshTelemetryAsync());
        ExitAppCommand = new RelayCommand(ExecuteExitApp);
        Updates = new UpdateViewModel(() => AutoCheckUpdates, () => IsFullscreenActive);
        OpenCustomizationCommand = new RelayCommand(() => OpenCustomizationRequested?.Invoke());
        OpenStartMenuCommand = new RelayCommand(ExecuteOpenStartMenu);
        OpenWinXMenuCommand = new RelayCommand(ExecuteOpenWinXMenu);
        ShowDesktopCommand = new RelayCommand(ExecuteShowDesktop);
        OpenQuickSettingsCommand = new RelayCommand(ExecuteOpenQuickSettings);
        OpenNotificationsCommand = new RelayCommand(ExecuteOpenNotifications);
        OpenVolumeMixerCommand = new RelayCommand(ExecuteOpenVolumeMixer);
        OpenNetworkSettingsCommand = new RelayCommand(ExecuteOpenNetworkSettings);
        ToggleStartButtonCommand = new RelayCommand(ExecuteToggleStartButton);
        ToggleSystemTrayClusterCommand = new RelayCommand(ExecuteToggleSystemTrayCluster);
        OpenTrayOverflowCommand = new RelayCommand(ExecuteOpenTrayOverflow);

        // Recycle Bin & Shell Commands
        EmptyRecycleBinCommand = new RelayCommand(ExecuteEmptyRecycleBin);
        OpenRecycleBinCommand = new RelayCommand(ExecuteOpenRecycleBin);
        OpenDownloadsCommand = new RelayCommand(ExecuteOpenDownloads);
        RefreshWeatherCommand = new RelayCommand(async () => await RefreshWeatherManualAsync());

        // Customization Commands
        AddCustomShortcutCommand = new RelayCommand(ExecuteAddCustomShortcut);
        RemoveShortcutCommand = new RelayCommand(ExecuteRemoveShortcut);
        MoveShortcutUpCommand = new RelayCommand(ExecuteMoveShortcutUp);
        MoveShortcutDownCommand = new RelayCommand(ExecuteMoveShortcutDown);
        MoveWidgetUpCommand = new RelayCommand(ExecuteMoveWidgetUp);
        MoveWidgetDownCommand = new RelayCommand(ExecuteMoveWidgetDown);
        ApplyThemeCommand = new RelayCommand(ExecuteApplyTheme);
        ApplyAccentCommand = new RelayCommand(ExecuteApplyAccent);
        ToggleBarTransparencyCommand = new RelayCommand(() => IsBarTransparent = !IsBarTransparent);
        SetBarHeightCommand = new RelayCommand(param =>
        {
            if (param is double d) BarHeightDip = d;
            else if (param is float f) BarHeightDip = f;
            else if (param is int i) BarHeightDip = i;
            else if (param is string s && double.TryParse(s, out double parsed)) BarHeightDip = parsed;
        });
        ToggleDesktopWidgetEditModeCommand = new RelayCommand(() => IsDesktopWidgetEditMode = !IsDesktopWidgetEditMode);
        IncreaseDesktopWidgetsWidthCommand = new RelayCommand(() => DesktopWidgetsWidthDip = Math.Min(600.0, DesktopWidgetsWidthDip + 20.0));
        DecreaseDesktopWidgetsWidthCommand = new RelayCommand(() => DesktopWidgetsWidthDip = Math.Max(320.0, DesktopWidgetsWidthDip - 20.0));
        ResetDesktopWidgetsLayoutCommand = new RelayCommand(ExecuteResetDesktopWidgetsLayout);
        ToggleDesktopCalendarWidgetCommand = new RelayCommand(() => ShowDesktopCalendarWidget = !ShowDesktopCalendarWidget);
        ToggleDesktopWeatherWidgetCommand = new RelayCommand(() => ShowDesktopWeatherWidget = !ShowDesktopWeatherWidget);
        ToggleDesktopPomodoroWidgetCommand = new RelayCommand(() => ShowDesktopPomodoroWidget = !ShowDesktopPomodoroWidget);
        PomodoroToggleCommand = new RelayCommand(() => _pomodoroService.ToggleStartPause());
        PomodoroResetCommand = new RelayCommand(() => _pomodoroService.Reset());
        PomodoroSkipCommand = new RelayCommand(() => _pomodoroService.SkipToNext());
        PomodoroSetModeCommand = new RelayCommand(p =>
        {
            if (p is PomodoroMode mode) _pomodoroService.SetMode(mode);
            else if (p is string modeStr && Enum.TryParse<PomodoroMode>(modeStr, true, out var parsed))
                _pomodoroService.SetMode(parsed);
        });
        ToggleDockWidgetsViewModeCommand = new RelayCommand(() => IsDockWidgetsGalleryView = !IsDockWidgetsGalleryView);
        SetDockWidgetsGalleryViewCommand = new RelayCommand(() => IsDockWidgetsGalleryView = true);
        SetDockWidgetsListViewCommand = new RelayCommand(() => IsDockWidgetsGalleryView = false);

        // Initialize Themes & Accents
        InitializeThemesAndAccents();
        _currentTheme = AvailableThemes[0];
        MarkActiveTheme();
        _currentAccent = AvailableAccents.FirstOrDefault(a => a.Color == _currentTheme.DefaultAccent) ?? AvailableAccents[0];

        // Clean Dock initialization: no fake emoji shortcuts & all dock widgets IsVisible = false by default!
        InitializeCleanPinnedShortcuts();
        InitializeDockWidgets();

        // Sprint 11-A: Grouped Dock Widgets by App with sorting and category filter
        GroupedDockWidgets = new ListCollectionView(DockWidgets);
        GroupedDockWidgets.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DockWidgetItem.AppGroup)));
        GroupedDockWidgets.SortDescriptions.Add(new SortDescription(nameof(DockWidgetItem.AppGroupOrder), ListSortDirection.Ascending));
        GroupedDockWidgets.Filter = obj =>
        {
            if (obj is not DockWidgetItem item) return false;
            if (string.IsNullOrEmpty(_selectedWidgetGroupFilter) || _selectedWidgetGroupFilter == "Todos")
                return true;
            return string.Equals(item.AppGroup, _selectedWidgetGroupFilter, StringComparison.OrdinalIgnoreCase);
        };

        AllGroupedDockWidgets = new ListCollectionView(DockWidgets);
        AllGroupedDockWidgets.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DockWidgetItem.AppGroup)));
        AllGroupedDockWidgets.SortDescriptions.Add(new SortDescription(nameof(DockWidgetItem.AppGroupOrder), ListSortDirection.Ascending));

        SetWidgetFilterCommand = new RelayCommand(param =>
        {
            if (param is string filter)
            {
                SelectedWidgetGroupFilter = filter;
            }
        });

        // Populate open windows and pinned apps BEFORE loading customizations so candidates are already present
        RefreshOpenWindowsAndDockApps();

        // Restore and apply all saved user customizations (Theme, Accent, Edge, Widgets & Dock Order)
        LoadSavedCustomizations();

        // Start Fast Timer: exactly 500ms for responsive fullscreen auto-hide and dock app updates
        _fastTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _fastTimer.Tick += (_, _) => RefreshFastState();
        _fastTimer.Start();

        // Clicking the dock activates the dock itself, so GetForegroundWindow() at click time is always WinDock.
        // Track the last foreground window of OTHER processes to know which app was in front before the click.
        _lastExternalForeground = Win32Interop.GetForegroundWindow();
        _foregroundHookProc = OnForegroundChanged;
        _foregroundHook = Win32Interop.SetWinEventHook(
            Win32Interop.EVENT_SYSTEM_FOREGROUND, Win32Interop.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, _foregroundHookProc, 0, 0,
            Win32Interop.WINEVENT_OUTOFCONTEXT | Win32Interop.WINEVENT_SKIPOWNPROCESS);

        _telemetryTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2.5)
        };
        _telemetryTimer.Tick += async (_, _) => await RefreshTelemetryAsync();
        _telemetryTimer.Start();

        RefreshFastState();
        _ = RefreshTelemetryAsync();
        StartAutoThemeTimer();
    }

    private void InitializeThemesAndAccents()
    {
        AvailableAccents.Add(new AccentColorOption { Name = "Ciano Elétrico", Color = (Color)ColorConverter.ConvertFromString("#38BDF8") });
        AvailableAccents.Add(new AccentColorOption { Name = "Esmeralda Neon", Color = (Color)ColorConverter.ConvertFromString("#10B981") });
        AvailableAccents.Add(new AccentColorOption { Name = "Roxo Cósmico", Color = (Color)ColorConverter.ConvertFromString("#A855F7") });
        AvailableAccents.Add(new AccentColorOption { Name = "Rosa Choque", Color = (Color)ColorConverter.ConvertFromString("#F43F5E") });
        AvailableAccents.Add(new AccentColorOption { Name = "Âmbar Solar", Color = (Color)ColorConverter.ConvertFromString("#F59E0B") });
        AvailableAccents.Add(new AccentColorOption { Name = "Azul Safira", Color = (Color)ColorConverter.ConvertFromString("#3B82F6") });
        AvailableAccents.Add(new AccentColorOption { Name = "Laranja Chama", Color = (Color)ColorConverter.ConvertFromString("#F97316") });
        AvailableAccents.Add(new AccentColorOption { Name = "Tokyo Blue", Color = (Color)ColorConverter.ConvertFromString("#7AA2F7") });
        AvailableAccents.Add(new AccentColorOption { Name = "Gelo Nórdico", Color = (Color)ColorConverter.ConvertFromString("#88C0D0") });
        AvailableAccents.Add(new AccentColorOption { Name = "Vermelho Carmesim", Color = (Color)ColorConverter.ConvertFromString("#EF4444") });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "grafite",
            Name = "Grafite",
            Description = "Grafite neutro, contornos finos e destaque azul (estilo Maestri)",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#18181B"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#2A2A2E"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#1F1F23"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#2A2A2F"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#323238"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#141416"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#1C1C1F"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#2C2C31"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#3B82F6")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "grafite_claro",
            Name = "Grafite Claro",
            Description = "Off-white e cinza claro, contornos finos e destaque azul (para o dia)",
            IsLight = true,
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#F4F4F5"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#E4E4E7"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#EBEBED"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#E4E4E7"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#DADADF"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#F4F4F5"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#FFFFFF"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#E4E4E7"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#2563EB")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "dark_glass",
            Name = "Dark Glass",
            Description = "Fundo escuro profundo com blur e reflexos sutis",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#111318"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#223344"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#1A1E29"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#262F40"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#2E3A50"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#0E1117"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#161B24"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#2B3442"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#38BDF8")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "oled_pure",
            Name = "OLED Blackout",
            Description = "Preto absoluto com alto contraste para telas OLED",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#000000"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#1A1A1A"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#0F0F0F"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#1E1E1E"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#2A2A2A"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#050505"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#111111"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#222222"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#10B981")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "frosted_glass",
            Name = "Frosted Glass",
            Description = "Vidro translúcido luminoso estilo aero moderno",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#232B3A"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#3D4C64"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#2C374A"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#3A4860"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#475775"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#1B2230"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#263143"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#3E4D65"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#60A5FA")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "cyberpunk",
            Name = "Cyberpunk Synth",
            Description = "Paleta vibrante com tons de neon, violeta e ciano",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#0F0D1C"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#382352"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#1B172E"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#2D264E"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#3B3166"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#0A0914"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#161226"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#3D295C"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#F43F5E")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "midnight_blue",
            Name = "Midnight Blue",
            Description = "Azul marinho noturno elegante e sóbrio",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#0B1120"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#1E293B"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#131C31"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#1E2D4E"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#253860"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#070B14"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#0F172A"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#1E293B"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#3B82F6")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "forest_emerald",
            Name = "Forest Emerald",
            Description = "Tons profundos de esmeralda e floresta temperada",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#091A13"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#163A2B"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#10261C"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#193D2C"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#214E3A"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#06120D"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#0D2017"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#1A4130"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#10B981")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "sunset_crimson",
            Name = "Sunset Crimson",
            Description = "Degradê suave crepúsculo avermelhado e rubi",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#1A0C11"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#3B1724"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#241118"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#361924"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#482230"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#12070B"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#1F0E14"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#3D1B28"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#FB7185")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "tokyo_night",
            Name = "Tokyo Night",
            Description = "Inspirado nas noites iluminadas de Shibuya e Shinjuku",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#16161E"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#272A3E"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#1F202E"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#2D3045"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#3B3F5B"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#13131A"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#1A1B26"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#2E324D"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#7AA2F7")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "nordic_frost",
            Name = "Nordic Frost",
            Description = "Azul ártico e ardósia boreal minimalista",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#182026"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#2B3842"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#202B33"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#2D3C47"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#394B59"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#12191E"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#1B242B"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#303E4A"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#88C0D0")
        });

        AvailableThemes.Add(new ThemePreset
        {
            Id = "solar_amber",
            Name = "Solar Amber",
            Description = "Dourado aconchegante com tons terrosos quentes",
            BarBackgroundColor = (Color)ColorConverter.ConvertFromString("#1A1409"),
            BarBorderColor = (Color)ColorConverter.ConvertFromString("#3B2E15"),
            PillBackgroundColor = (Color)ColorConverter.ConvertFromString("#241C0E"),
            PillHoverColor = (Color)ColorConverter.ConvertFromString("#362B16"),
            PillActiveColor = (Color)ColorConverter.ConvertFromString("#47391D"),
            WindowBackgroundColor = (Color)ColorConverter.ConvertFromString("#120E06"),
            WindowCardColor = (Color)ColorConverter.ConvertFromString("#1F170B"),
            WindowBorderColor = (Color)ColorConverter.ConvertFromString("#3D3016"),
            DefaultAccent = (Color)ColorConverter.ConvertFromString("#F59E0B")
        });
    }

    /// <summary>
    /// Requirement (1): Remove all fake pre-populated emoji shortcuts (Explorer, Google, PowerShell, etc.).
    /// Starts 100% clean with only real user-pinned apps saved in settings.
    /// </summary>
    private void InitializeCleanPinnedShortcuts()
    {
        PinnedShortcuts.Clear();

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string settingsFile = Path.Combine(appData, "WinDock", "dock_settings.json");

        // If dock_settings.json didn't exist yet, clear any pre-populated defaults so dock starts 100% clean
        if (!File.Exists(settingsFile))
        {
            _dockSettingsService.CurrentSettings.PinnedShortcuts.Clear();
            _dockSettingsService.SaveSettings();
        }
        else
        {
            // Clean out any obsolete emoji placeholders if present in existing json
            _dockSettingsService.CurrentSettings.PinnedShortcuts.RemoveAll(s =>
                s.TargetPath.Equals("discord", StringComparison.OrdinalIgnoreCase) ||
                s.TargetPath.Equals("steam", StringComparison.OrdinalIgnoreCase) ||
                s.TargetPath.Contains("google.com", StringComparison.OrdinalIgnoreCase) ||
                s.TargetPath.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) ||
                s.TargetPath.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase));
            _dockSettingsService.SaveSettings();
        }

        SyncPinnedShortcutsFromSettings();
    }

    private void SyncPinnedShortcutsFromSettings()
    {
        PinnedShortcuts.Clear();
        foreach (var shortcut in _dockSettingsService.CurrentSettings.PinnedShortcuts)
        {
            var icon = ExtractIconForPath(shortcut.TargetPath);
            PinnedShortcuts.Add(new PinnedShortcutItem(LaunchPinnedShortcut)
            {
                Id = shortcut.Id,
                Name = shortcut.Title,
                TargetPath = shortcut.TargetPath,
                Arguments = shortcut.Arguments,
                CustomIcon = icon
            });
        }
    }

    /// <summary>
    /// Requirement (1): Set all DockWidgets IsVisible=false by default so the dock starts 100% clean.
    /// When any widget is made visible, AreWidgetsVisible is automatically turned on.
    /// </summary>
    private void InitializeDockWidgets()
    {
        DockWidgets.Clear();

        void AddWidget(DockWidgetItem item)
        {
            item.MoveLeftCommand = new RelayCommand(() => MoveDockItemLeft(item));
            item.MoveRightCommand = new RelayCommand(() => MoveDockItemRight(item));
            item.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(DockWidgetItem.IsVisible))
                {
                    if (item.IsVisible)
                    {
                        AreWidgetsVisible = true;
                    }
                    OnPropertyChanged(nameof(ActiveWidgetsCount));
                    SyncUnifiedDockStrip();
                    SaveAllCustomizationsToDisk();
                }
                else if (e.PropertyName == nameof(DockWidgetItem.Size))
                {
                    SaveAllCustomizationsToDisk();
                }
            };
            DockWidgets.Add(item);
        }

        // 1. STEAM WIDGETS (6 modular widgets)
        AddWidget(new DockWidgetItem
        {
            Id = "steam-jump-in",
            Title = "Steam: Continuar Jogando",
            IconKind = "play",
            Description = "1-clique para continuar o último jogo com banner e ícone oficial",
            AppGroup = "Steam",
            AppIconKind = "gamepad-2",
            AppGroupDescription = "Módulos integrados ao cliente oficial da Steam",
            AppGroupOrder = 1,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "steam-recent",
            Title = "Steam: Jogos Recentes",
            IconKind = "gamepad-2",
            Description = "Estante dos 1, 2 ou 3 últimos jogos com ícones originais",
            AppGroup = "Steam",
            AppIconKind = "gamepad-2",
            AppGroupDescription = "Módulos integrados ao cliente oficial da Steam",
            AppGroupOrder = 1,
            IsVisible = false,
            Size = DockWidgetSize.Size1x3
        });

        AddWidget(new DockWidgetItem
        {
            Id = "steam-downloads",
            Title = "Steam: Downloads & Updates",
            IconKind = "download",
            Description = "Progresso de download/atualização com barra e porcentagem",
            AppGroup = "Steam",
            AppIconKind = "gamepad-2",
            AppGroupDescription = "Módulos integrados ao cliente oficial da Steam",
            AppGroupOrder = 1,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "steam-now-playing",
            Title = "Steam: Sessão & Perfil",
            IconKind = "user",
            Description = "Nome de perfil, avatar/ícone Steam e jogo em execução",
            AppGroup = "Steam",
            AppIconKind = "gamepad-2",
            AppGroupDescription = "Módulos integrados ao cliente oficial da Steam",
            AppGroupOrder = 1,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "steam-hub",
            Title = "Steam: Atalhos Rápidos",
            IconKind = "app-window",
            Description = "Acesso rápido com ícone oficial (Biblioteca, Amigos, Prints)",
            AppGroup = "Steam",
            AppIconKind = "gamepad-2",
            AppGroupDescription = "Módulos integrados ao cliente oficial da Steam",
            AppGroupOrder = 1,
            IsVisible = false,
            Size = DockWidgetSize.Size1x1
        });

        AddWidget(new DockWidgetItem
        {
            Id = "steam-storage",
            Title = "Steam: Espaço da Biblioteca",
            IconKind = "hard-drive",
            Description = "Espaço ocupado no SSD e destaque do maior jogo instalado",
            AppGroup = "Steam",
            AppIconKind = "gamepad-2",
            AppGroupDescription = "Módulos integrados ao cliente oficial da Steam",
            AppGroupOrder = 1,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        // 2. DISCORD WIDGETS (6 Módulos Oficiais)
        AddWidget(new DockWidgetItem
        {
            Id = "discord",
            Title = "Discord: Sessão & Status",
            IconKind = "message-square",
            Description = "Status da sessão, presença rica e atalho de ativação",
            AppGroup = "Discord",
            AppIconKind = "message-square",
            AppGroupDescription = "Integração completa com chamadas de voz e atividade",
            AppGroupOrder = 2,
            IsVisible = false,
            Size = DockWidgetSize.Size1x1
        });

        AddWidget(new DockWidgetItem
        {
            Id = "discord-voice",
            Title = "Discord: Chamada de Voz",
            IconKind = "headphones",
            Description = "Detecção de chamada de voz ativa com cronômetro em tempo real",
            AppGroup = "Discord",
            AppIconKind = "message-square",
            AppGroupDescription = "Integração completa com chamadas de voz e atividade",
            AppGroupOrder = 2,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "discord-controls",
            Title = "Discord: Controles de Voz",
            IconKind = "mic",
            Description = "Controles rápidos para mutar microfone e ensurdecer áudio",
            AppGroup = "Discord",
            AppIconKind = "message-square",
            AppGroupDescription = "Integração completa com chamadas de voz e atividade",
            AppGroupOrder = 2,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "discord-mentions",
            Title = "Discord: Menções & Não Lidas",
            IconKind = "at-sign",
            Description = "Contador de menções pendentes com badge numérico",
            AppGroup = "Discord",
            AppIconKind = "message-square",
            AppGroupDescription = "Integração completa com chamadas de voz e atividade",
            AppGroupOrder = 2,
            IsVisible = false,
            Size = DockWidgetSize.Size1x1
        });

        AddWidget(new DockWidgetItem
        {
            Id = "discord-channel",
            Title = "Discord: Canal & Servidor",
            IconKind = "hash",
            Description = "Canal e servidor em foco com pílula de iniciais",
            AppGroup = "Discord",
            AppIconKind = "message-square",
            AppGroupDescription = "Integração completa com chamadas de voz e atividade",
            AppGroupOrder = 2,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "discord-hub",
            Title = "Discord: Atalhos Rápidos",
            IconKind = "zap",
            Description = "Acesso rápido com links diretos para DMs, Amigos e Ajustes de Voz",
            AppGroup = "Discord",
            AppIconKind = "message-square",
            AppGroupDescription = "Integração completa com chamadas de voz e atividade",
            AppGroupOrder = 2,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        // 3. MÍDIA & YOUTUBE WIDGET
        AddWidget(new DockWidgetItem
        {
            Id = "media",
            Title = "Mídia & YouTube",
            IconKind = "play",
            Description = "Player com reprodução ativa, YouTube e controles de faixa",
            AppGroup = "Mídia & YouTube",
            AppIconKind = "eighth-notes",
            AppGroupDescription = "Controle multimídia do Windows e reprodução ativa",
            AppGroupOrder = 3,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        // 4. SISTEMA & HARDWARE WIDGETS
        AddWidget(new DockWidgetItem
        {
            Id = "hardware",
            Title = "Monitor de Hardware",
            IconKind = "cpu",
            Description = "Gauges de CPU, GPU e memória RAM em tempo real",
            AppGroup = "Sistema & Hardware",
            AppIconKind = "cpu",
            AppGroupDescription = "Sensores de CPU/RAM/GPU, contador de IA e relógio",
            AppGroupOrder = 4,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "ai",
            Title = "Resumo IA",
            IconKind = "sparkles",
            Description = "Contador de requisições de IA e modelos ativos",
            AppGroup = "Sistema & Hardware",
            AppIconKind = "cpu",
            AppGroupDescription = "Sensores de CPU/RAM/GPU, contador de IA e relógio",
            AppGroupOrder = 4,
            IsVisible = false,
            Size = DockWidgetSize.Size1x1
        });

        AddWidget(new DockWidgetItem
        {
            Id = "clock",
            Title = "Relógio & Calendário",
            IconKind = "clock",
            Description = "Horário preciso, data e dia da semana",
            AppGroup = "Sistema & Hardware",
            AppIconKind = "cpu",
            AppGroupDescription = "Sensores de CPU/RAM/GPU, contador de IA, relógio, calendário e clima",
            AppGroupOrder = 4,
            IsVisible = false,
            Size = DockWidgetSize.Size1x2
        });

        AddWidget(new DockWidgetItem
        {
            Id = "calendar",
            Title = "Calendário",
            IconKind = "calendar",
            Description = "Folhinha com dia da semana, número do mês e data completa",
            AppGroup = "Sistema & Hardware",
            AppIconKind = "cpu",
            AppGroupDescription = "Sensores de CPU/RAM/GPU, contador de IA, relógio, calendário e clima",
            AppGroupOrder = 4,
            IsVisible = true,
            Size = DockWidgetSize.Size1x1
        });

        AddWidget(new DockWidgetItem
        {
            Id = "weather",
            Title = "Clima & Temperatura",
            IconKind = "sun",
            Description = "Temperatura atual, condição climática e cidade em tempo real",
            AppGroup = "Sistema & Hardware",
            AppIconKind = "cpu",
            AppGroupDescription = "Sensores de CPU/RAM/GPU, contador de IA, relógio, calendário e clima",
            AppGroupOrder = 4,
            IsVisible = true,
            Size = DockWidgetSize.Size1x1
        });

        AddWidget(new DockWidgetItem
        {
            Id = "pomodoro",
            Title = "Pomodoro & Foco",
            IconKind = "clock",
            Description = "Temporizador de foco e pausas produtivas com progresso circular",
            AppGroup = "Produtividade",
            AppIconKind = "clock",
            AppGroupDescription = "Temporizadores de foco, sessões e pausas de produtividade",
            AppGroupOrder = 5,
            IsVisible = true,
            Size = DockWidgetSize.Size1x2
        });
    }

    private void LoadSavedCustomizations()
    {
        _isLoadingCustomizations = true;
        try
        {
            var settings = _dockSettingsService.CurrentSettings;

            // 1. Edge, BarHeightDip & Transparency
            CurrentEdge = settings.Edge;
            _isBarTransparent = settings.IsBarTransparent;
            OnPropertyChanged(nameof(IsBarTransparent));
            if (settings.BarHeightDip >= MinBarHeight && settings.BarHeightDip <= MaxBarHeight)
            {
                _barHeightDip = settings.BarHeightDip;
                OnPropertyChanged(nameof(BarHeightDip));
                OnPropertyChanged(nameof(DockScale));
                OnPropertyChanged(nameof(BarHeightText));
            }

            // 2. AreWidgetsVisible
            AreWidgetsVisible = settings.AreDesktopWidgetsVisible;
            _isDockWidgetsGalleryView = settings.IsDockWidgetsGalleryView;
            OnPropertyChanged(nameof(IsDockWidgetsGalleryView));
            OnPropertyChanged(nameof(IsDockWidgetsListView));
            _showStartButton = settings.ShowStartButton;
            OnPropertyChanged(nameof(ShowStartButton));
            _showSystemTrayCluster = settings.ShowSystemTrayCluster;
            OnPropertyChanged(nameof(ShowSystemTrayCluster));
            _showTrayClock = settings.ShowTrayClock;
            OnPropertyChanged(nameof(ShowTrayClock));
            _showRecycleBin = settings.ShowRecycleBin;
            OnPropertyChanged(nameof(ShowRecycleBin));
            _showDownloads = settings.ShowDownloads;
            OnPropertyChanged(nameof(ShowDownloads));
            _showShelf = settings.ShowShelf;
            OnPropertyChanged(nameof(ShowShelf));
            AutoGameMode = settings.AutoGameMode;
            _quickSearchEnabled = settings.QuickSearchEnabled;
            OnPropertyChanged(nameof(QuickSearchEnabled));
            _showGamePerfOverlay = settings.ShowGamePerfOverlay;
            OnPropertyChanged(nameof(ShowGamePerfOverlay));
            _autoCheckUpdates = settings.AutoCheckUpdates;
            OnPropertyChanged(nameof(AutoCheckUpdates));
            _autoAccentFromWallpaper = settings.AutoAccentFromWallpaper;
            _nightThemeEnabled = settings.NightThemeEnabled;
            _nightThemeId = string.IsNullOrWhiteSpace(settings.NightThemeId) ? "grafite" : settings.NightThemeId;
            _nightStartHour = Math.Clamp(settings.NightStartHour, 0, 23);
            _dayStartHour = Math.Clamp(settings.DayStartHour, 0, 23);
            OnPropertyChanged(nameof(AutoAccentFromWallpaper));
            OnPropertyChanged(nameof(NightThemeEnabled));
            OnPropertyChanged(nameof(NightThemeName));

            _showDesktopHardwareWidget = settings.ShowDesktopHardwareWidget;
            OnPropertyChanged(nameof(ShowDesktopHardwareWidget));
            _showDesktopMediaWidget = settings.ShowDesktopMediaWidget;
            OnPropertyChanged(nameof(ShowDesktopMediaWidget));
            _showDesktopSteamWidget = settings.ShowDesktopSteamWidget;
            OnPropertyChanged(nameof(ShowDesktopSteamWidget));
            _showDesktopDiscordWidget = settings.ShowDesktopDiscordWidget;
            OnPropertyChanged(nameof(ShowDesktopDiscordWidget));
            _showDesktopAiWidget = settings.ShowDesktopAiWidget;
            OnPropertyChanged(nameof(ShowDesktopAiWidget));
            _desktopWidgetsWidthDip = Math.Clamp(settings.DesktopWidgetsWidthDip > 0 ? settings.DesktopWidgetsWidthDip : 380.0, 320.0, 600.0);
            OnPropertyChanged(nameof(DesktopWidgetsWidthDip));
            _isDesktopWidgetEditMode = settings.IsDesktopWidgetEditMode;
            OnPropertyChanged(nameof(IsDesktopWidgetEditMode));

            _desktopHardwareX = settings.DesktopHardwareX;
            OnPropertyChanged(nameof(DesktopHardwareX));
            _desktopHardwareY = settings.DesktopHardwareY;
            OnPropertyChanged(nameof(DesktopHardwareY));
            _desktopHardwareWidth = settings.DesktopHardwareWidth > 0 ? settings.DesktopHardwareWidth : 380.0;
            OnPropertyChanged(nameof(DesktopHardwareWidth));

            _desktopMediaX = settings.DesktopMediaX;
            OnPropertyChanged(nameof(DesktopMediaX));
            _desktopMediaY = settings.DesktopMediaY;
            OnPropertyChanged(nameof(DesktopMediaY));
            _desktopMediaWidth = settings.DesktopMediaWidth > 0 ? settings.DesktopMediaWidth : 380.0;
            OnPropertyChanged(nameof(DesktopMediaWidth));

            _desktopSteamX = settings.DesktopSteamX;
            OnPropertyChanged(nameof(DesktopSteamX));
            _desktopSteamY = settings.DesktopSteamY;
            OnPropertyChanged(nameof(DesktopSteamY));
            _desktopSteamWidth = settings.DesktopSteamWidth > 0 ? settings.DesktopSteamWidth : 680.0;
            OnPropertyChanged(nameof(DesktopSteamWidth));

            _desktopDiscordX = settings.DesktopDiscordX;
            OnPropertyChanged(nameof(DesktopDiscordX));
            _desktopDiscordY = settings.DesktopDiscordY;
            OnPropertyChanged(nameof(DesktopDiscordY));
            _desktopDiscordWidth = settings.DesktopDiscordWidth > 0 ? settings.DesktopDiscordWidth : 380.0;
            OnPropertyChanged(nameof(DesktopDiscordWidth));

            _desktopAiX = settings.DesktopAiX;
            OnPropertyChanged(nameof(DesktopAiX));
            _desktopAiY = settings.DesktopAiY;
            OnPropertyChanged(nameof(DesktopAiY));
            _desktopAiWidth = settings.DesktopAiWidth > 0 ? settings.DesktopAiWidth : 380.0;
            OnPropertyChanged(nameof(DesktopAiWidth));

            _showDesktopCalendarWidget = settings.ShowDesktopCalendarWidget;
            OnPropertyChanged(nameof(ShowDesktopCalendarWidget));
            _desktopCalendarX = settings.DesktopCalendarX;
            OnPropertyChanged(nameof(DesktopCalendarX));
            _desktopCalendarY = settings.DesktopCalendarY;
            OnPropertyChanged(nameof(DesktopCalendarY));
            _desktopCalendarWidth = settings.DesktopCalendarWidth > 0 ? settings.DesktopCalendarWidth : 380.0;
            OnPropertyChanged(nameof(DesktopCalendarWidth));

            Halftone.Load(settings.Halftone);
            _showDesktopWeatherWidget = settings.ShowDesktopWeatherWidget;
            OnPropertyChanged(nameof(ShowDesktopWeatherWidget));
            _desktopWeatherX = settings.DesktopWeatherX;
            OnPropertyChanged(nameof(DesktopWeatherX));
            _desktopWeatherY = settings.DesktopWeatherY;
            OnPropertyChanged(nameof(DesktopWeatherY));
            _desktopWeatherWidth = settings.DesktopWeatherWidth > 0 ? settings.DesktopWeatherWidth : 380.0;
            OnPropertyChanged(nameof(DesktopWeatherWidth));

            _showDesktopPomodoroWidget = settings.ShowDesktopPomodoroWidget;
            OnPropertyChanged(nameof(ShowDesktopPomodoroWidget));
            _desktopPomodoroX = settings.DesktopPomodoroX;
            OnPropertyChanged(nameof(DesktopPomodoroX));
            _desktopPomodoroY = settings.DesktopPomodoroY;
            OnPropertyChanged(nameof(DesktopPomodoroY));
            _desktopPomodoroWidth = settings.DesktopPomodoroWidth > 0 ? settings.DesktopPomodoroWidth : 380.0;
            OnPropertyChanged(nameof(DesktopPomodoroWidth));
            OnPropertyChanged(nameof(DesktopActiveWidgetsCount));

            // 3. Theme & Accent
            if (!string.IsNullOrWhiteSpace(settings.SelectedThemeId))
            {
                var matchedTheme = AvailableThemes.FirstOrDefault(t =>
                    string.Equals(t.Id, settings.SelectedThemeId, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.Id.Replace("-", "_"), settings.SelectedThemeId.Replace("-", "_"), StringComparison.OrdinalIgnoreCase));
                if (matchedTheme != null)
                {
                    _currentTheme = matchedTheme;
                    MarkActiveTheme();
                }
            }

            if (!string.IsNullOrWhiteSpace(settings.SelectedAccentHex))
            {
                var matchedAccent = AvailableAccents.FirstOrDefault(a =>
                    string.Equals(a.ColorHex, settings.SelectedAccentHex, StringComparison.OrdinalIgnoreCase));
                if (matchedAccent != null)
                {
                    _currentAccent = matchedAccent;
                }
                else
                {
                    try
                    {
                        var col = (Color)ColorConverter.ConvertFromString(settings.SelectedAccentHex);
                        var customAccent = new AccentColorOption { Name = "Personalizado", Color = col };
                        AvailableAccents.Insert(0, customAccent);
                        _currentAccent = customAccent;
                    }
                    catch
                    {
                    }
                }
            }

            // Apply theme resources immediately
            ApplyTheme(_currentTheme, _currentAccent?.Color);
            OnPropertyChanged(nameof(CurrentTheme));
            OnPropertyChanged(nameof(CurrentAccent));

            // 4. Widget Visibility & Sizes
            if (settings.EnabledWidgets is { Count: > 0 })
            {
                foreach (var widget in DockWidgets)
                {
                    bool isEnabled = settings.EnabledWidgets.Any(w =>
                        string.Equals(w, widget.Id, StringComparison.OrdinalIgnoreCase) ||
                        (string.Equals(w, "steam", StringComparison.OrdinalIgnoreCase) && string.Equals(widget.Id, "steam-jump-in", StringComparison.OrdinalIgnoreCase)));
                    widget.IsVisible = isEnabled;

                    if (settings.WidgetSizes.TryGetValue(widget.Id, out var savedSize))
                    {
                        widget.Size = (DockWidgetSize)(int)savedSize;
                    }
                }
            }
            OnPropertyChanged(nameof(ActiveWidgetsCount));

            // 5. Dock Order Keys
            if (settings.DockOrderKeys is { Count: > 0 })
            {
                _customDockOrderKeys.Clear();
                _customDockOrderKeys.AddRange(settings.DockOrderKeys);
            }

            // 6. Sync Unified Dock Strip
            SyncUnifiedDockStrip();
        }
        catch
        {
            // Ignore error loading customizations
        }
        finally
        {
            _isLoadingCustomizations = false;
        }
    }

    public void LoadCustomizationsFromDisk() => LoadSavedCustomizations();

    public void SaveAllCustomizationsToDisk()
    {
        if (_isLoadingCustomizations || _isDisposed || App.IsSnapshotMode)
        {
            return;
        }

        try
        {
            var settings = _dockSettingsService.CurrentSettings;
            settings.Edge = CurrentEdge;
            settings.BarHeightDip = BarHeightDip;
            settings.IsBarTransparent = IsBarTransparent;
            settings.AreDesktopWidgetsVisible = AreWidgetsVisible;
            settings.IsDockWidgetsGalleryView = IsDockWidgetsGalleryView;
            settings.ShowStartButton = ShowStartButton;
            settings.ShowSystemTrayCluster = ShowSystemTrayCluster;
            settings.ShowTrayClock = ShowTrayClock;
            settings.ShowRecycleBin = ShowRecycleBin;
            settings.ShowDownloads = ShowDownloads;
            settings.ShowShelf = ShowShelf;
            settings.AutoGameMode = AutoGameMode;
            settings.QuickSearchEnabled = QuickSearchEnabled;
            settings.ShowGamePerfOverlay = ShowGamePerfOverlay;
            settings.AutoCheckUpdates = AutoCheckUpdates;
            settings.AutoAccentFromWallpaper = _autoAccentFromWallpaper;
            settings.NightThemeEnabled = _nightThemeEnabled;
            settings.NightThemeId = _nightThemeId;
            settings.NightStartHour = _nightStartHour;
            settings.DayStartHour = _dayStartHour;
            settings.ShowDesktopHardwareWidget = ShowDesktopHardwareWidget;
            settings.ShowDesktopMediaWidget = ShowDesktopMediaWidget;
            settings.ShowDesktopSteamWidget = ShowDesktopSteamWidget;
            settings.ShowDesktopDiscordWidget = ShowDesktopDiscordWidget;
            settings.ShowDesktopAiWidget = ShowDesktopAiWidget;
            settings.DesktopWidgetsWidthDip = DesktopWidgetsWidthDip;
            settings.IsDesktopWidgetEditMode = IsDesktopWidgetEditMode;

            settings.DesktopHardwareX = DesktopHardwareX;
            settings.DesktopHardwareY = DesktopHardwareY;
            settings.DesktopHardwareWidth = DesktopHardwareWidth;

            settings.DesktopMediaX = DesktopMediaX;
            settings.DesktopMediaY = DesktopMediaY;
            settings.DesktopMediaWidth = DesktopMediaWidth;

            settings.DesktopSteamX = DesktopSteamX;
            settings.DesktopSteamY = DesktopSteamY;
            settings.DesktopSteamWidth = DesktopSteamWidth;

            settings.DesktopDiscordX = DesktopDiscordX;
            settings.DesktopDiscordY = DesktopDiscordY;
            settings.DesktopDiscordWidth = DesktopDiscordWidth;

            settings.DesktopAiX = DesktopAiX;
            settings.DesktopAiY = DesktopAiY;
            settings.DesktopAiWidth = DesktopAiWidth;

            settings.ShowDesktopCalendarWidget = ShowDesktopCalendarWidget;
            settings.DesktopCalendarX = DesktopCalendarX;
            settings.DesktopCalendarY = DesktopCalendarY;
            settings.DesktopCalendarWidth = DesktopCalendarWidth;

            settings.ShowDesktopWeatherWidget = ShowDesktopWeatherWidget;
            settings.Halftone = Halftone.Snapshot();
            settings.DesktopWeatherX = DesktopWeatherX;
            settings.DesktopWeatherY = DesktopWeatherY;
            settings.DesktopWeatherWidth = DesktopWeatherWidth;

            settings.ShowDesktopPomodoroWidget = ShowDesktopPomodoroWidget;
            settings.DesktopPomodoroX = DesktopPomodoroX;
            settings.DesktopPomodoroY = DesktopPomodoroY;
            settings.DesktopPomodoroWidth = DesktopPomodoroWidth;

            settings.SelectedThemeId = CurrentTheme?.Id ?? "dark-modern";
            settings.SelectedAccentHex = CurrentAccent?.ColorHex ?? "#007ACC";
            if (CurrentTheme != null)
            {
                settings.Theme = new DockTheme
                {
                    Id = CurrentTheme.Id,
                    Name = CurrentTheme.Name,
                    BackgroundColorHex = CurrentTheme.BarBackgroundColor.ToString(),
                    BorderColorHex = CurrentTheme.BarBorderColor.ToString(),
                    AccentColorHex = CurrentAccent?.ColorHex ?? CurrentTheme.DefaultAccent.ToString(),
                    TextColorHex = "#FFFFFFFF",
                    CardBackgroundColorHex = CurrentTheme.WindowCardColor.ToString(),
                    BlurRadius = 20,
                    Opacity = 0.95
                };
            }

            settings.EnabledWidgets.Clear();
            foreach (var widget in DockWidgets)
            {
                if (widget.IsVisible)
                {
                    settings.EnabledWidgets.Add(widget.Id);
                }
                settings.WidgetSizes[widget.Id] = (WidgetSize)(int)widget.Size;
            }

            settings.DockOrderKeys.Clear();
            if (_customDockOrderKeys.Count > 0)
            {
                settings.DockOrderKeys.AddRange(_customDockOrderKeys);
            }
            else
            {
                foreach (var item in DockStripItems)
                {
                    settings.DockOrderKeys.Add(item.DockOrderKey);
                }
            }

            _dockSettingsService.SaveSettings();
        }
        catch
        {
            // Ignore save errors
        }
    }

    public void ToggleWidgetVisibility(DockWidgetItem? widget)
    {
        if (widget == null) return;
        widget.IsVisible = !widget.IsVisible;
        if (widget.IsVisible)
        {
            AreWidgetsVisible = true;
        }
        SyncUnifiedDockStrip();
        SaveAllCustomizationsToDisk();
    }

    public IntPtr ExcludeWindowHandle
    {
        get => _excludeWindowHandle;
        set
        {
            if (_excludeWindowHandle != value)
            {
                _excludeWindowHandle = value;
                OnPropertyChanged();
                RefreshOpenWindowsAndDockApps();
            }
        }
    }

    public BarEdge CurrentEdge
    {
        get => _currentEdge;
        set
        {
            if (_currentEdge != value)
            {
                _currentEdge = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(EdgeLabel));
                OnPropertyChanged(nameof(IsAtBottom));
                OnPropertyChanged(nameof(IsTopEdge));
                UpdateBarTransparencyResources();
                EdgeChanged?.Invoke(this, EventArgs.Empty);
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool IsAtBottom => CurrentEdge == BarEdge.Bottom;
    public bool IsTopEdge { get => CurrentEdge == BarEdge.Top; set => CurrentEdge = value ? BarEdge.Top : BarEdge.Bottom; }
    public string EdgeLabel => CurrentEdge == BarEdge.Top ? "Topo" : "Base";

    public double BarHeightDip
    {
        get => _barHeightDip;
        set
        {
            double clamped = Math.Clamp(Math.Round(value), MinBarHeight, MaxBarHeight);
            if (Math.Abs(_barHeightDip - clamped) > 0.1)
            {
                _barHeightDip = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DockScale));
                OnPropertyChanged(nameof(BarHeightText));
                BarHeightChanged?.Invoke(this, clamped);
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DockScale => Math.Round(_barHeightDip / DefaultBarHeight, 3);
    public string BarHeightText => $"{BarHeightDip:0} px";

    public event EventHandler<double>? BarHeightChanged;

    public bool IsBarTransparent
    {
        get => _isBarTransparent;
        set
        {
            if (_isBarTransparent != value)
            {
                _isBarTransparent = value;
                OnPropertyChanged();
                UpdateBarTransparencyResources();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>
    /// Requirement (1): AreWidgetsVisible = false by default on startup.
    /// </summary>
    public bool AreWidgetsVisible
    {
        get => _areWidgetsVisible;
        set
        {
            if (_areWidgetsVisible != value)
            {
                _areWidgetsVisible = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(WidgetsToggleText));
                WidgetsVisibilityChanged?.Invoke(this, EventArgs.Empty);
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>
    /// Requirement (3): Active fullscreen detection state.
    /// </summary>
    public bool IsFullscreenActive
    {
        get => _isFullscreenActive;
        private set
        {
            if (_isFullscreenActive != value)
            {
                _isFullscreenActive = value;
                OnPropertyChanged();
                FullscreenStateChanged?.Invoke(this, value);
                ApplyGameMode();
            }
        }
    }

    public string WidgetsToggleText => AreWidgetsVisible ? "Widgets ON" : "Widgets OFF";
    public bool IsNativeTaskbarHidden => _nativeTaskbarService.IsNativeTaskbarHidden;
    public string NativeTaskbarStatusText => IsNativeTaskbarHidden ? "WinBar Oculta" : "WinBar Visível";

    public bool ShowStartButton
    {
        get => _showStartButton;
        set
        {
            if (_showStartButton != value)
            {
                _showStartButton = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowSystemTrayCluster
    {
        get => _showSystemTrayCluster;
        set
        {
            if (_showSystemTrayCluster != value)
            {
                _showSystemTrayCluster = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>Time under the network and volume icons of the tray cluster (independent of the clock widget).</summary>
    public bool ShowTrayClock
    {
        get => _showTrayClock;
        set
        {
            if (_showTrayClock != value)
            {
                _showTrayClock = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowRecycleBin
    {
        get => _showRecycleBin;
        set
        {
            if (_showRecycleBin != value)
            {
                _showRecycleBin = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDownloads
    {
        get => _showDownloads;
        set
        {
            if (_showDownloads != value)
            {
                _showDownloads = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>Shows the shelf item on the dock (the panel still opens when a drag reaches the dock or a screen edge).</summary>
    public bool ShowShelf
    {
        get => _showShelf;
        set
        {
            if (_showShelf != value)
            {
                _showShelf = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>Settings switch: game mode starts by itself when an app goes fullscreen.</summary>
    /// <summary>Windows' "Animation effects" setting (reduce animations off): the dock's bounces and slides follow it.</summary>
    public bool AnimationsEnabled => SystemParameters.ClientAreaAnimation;

    // ---------- Automatic theme (wallpaper accent, night theme) ----------

    public bool AutoAccentFromWallpaper
    {
        get => _autoAccentFromWallpaper;
        set
        {
            if (_autoAccentFromWallpaper == value) return;
            _autoAccentFromWallpaper = value;
            OnPropertyChanged();
            RefreshAutoTheme(force: true);
            SaveAllCustomizationsToDisk();
        }
    }

    public bool NightThemeEnabled
    {
        get => _nightThemeEnabled;
        set
        {
            if (_nightThemeEnabled == value) return;
            _nightThemeEnabled = value;
            OnPropertyChanged();
            RefreshAutoTheme(force: true);
            SaveAllCustomizationsToDisk();
        }
    }

    private ThemePreset? NightTheme => AvailableThemes.FirstOrDefault(t => t.Id == _nightThemeId);
    public string NightThemeName => NightTheme?.Name ?? "Grafite";
    public string NightHoursText => $"{_nightStartHour}h às {_dayStartHour}h";

    /// <summary>Settings button: cycles the night theme through the theme list.</summary>
    public ICommand CycleNightThemeCommand => _cycleNightThemeCommand ??= new RelayCommand(() =>
    {
        int i = AvailableThemes.IndexOf(NightTheme ?? AvailableThemes[0]);
        _nightThemeId = AvailableThemes[(i + 1) % AvailableThemes.Count].Id;
        OnPropertyChanged(nameof(NightThemeName));
        RefreshAutoTheme(force: true);
        SaveAllCustomizationsToDisk();
    });
    private ICommand? _cycleNightThemeCommand;

    public bool IsNightNow
    {
        get
        {
            int h = DateTime.Now.Hour;
            return _nightStartHour > _dayStartHour ? h >= _nightStartHour || h < _dayStartHour : h >= _nightStartHour && h < _dayStartHour;
        }
    }

    /// <summary>The accent in use comes from the wallpaper (for the settings hint).</summary>
    public Color? WallpaperAccentColor => _wallpaperAccent;

    /// <summary>Re-reads the wallpaper only when its path or date changed; reapplies the theme only when the result changed.</summary>
    private void RefreshAutoTheme(bool force = false)
    {
        if (_autoAccentFromWallpaper)
        {
            string? path = WallpaperAccent.ActiveWallpaperImage();
            EnsureWallpaperEngineWatcher();
            string key = path == null ? string.Empty : path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks;
            if (key != _wallpaperKey)
            {
                _wallpaperKey = key;
                _wallpaperAccent = path == null ? null : WallpaperAccent.FromImage(path);
                OnPropertyChanged(nameof(WallpaperAccentColor));
            }
        }
        string state = $"{_autoAccentFromWallpaper}|{_wallpaperAccent}|{_nightThemeEnabled && IsNightNow}|{_nightThemeId}";
        if (!force && state == _lastAutoThemeKey) return;
        _lastAutoThemeKey = state;
        if (_currentTheme != null) ApplyTheme(_currentTheme, _currentAccent?.Color);
    }

    private System.IO.FileSystemWatcher? _wallpaperEngineWatcher;

    /// <summary>Wallpaper Engine rewrites its config.json when the wallpaper changes: refresh the accent then (read only).</summary>
    private void EnsureWallpaperEngineWatcher()
    {
        if (_wallpaperEngineWatcher != null) return;
        string? cfg = WallpaperAccent.WallpaperEngineConfig();
        if (cfg == null) return;
        try
        {
            _wallpaperEngineWatcher = new System.IO.FileSystemWatcher(System.IO.Path.GetDirectoryName(cfg)!, "config.json")
            {
                NotifyFilter = System.IO.NotifyFilters.LastWrite | System.IO.NotifyFilters.Size,
                EnableRaisingEvents = true
            };
            // Writes come in bursts: wait a moment, then refresh on the UI thread.
            _wallpaperEngineWatcher.Changed += (_, _) => Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(800);
                _wallpaperKey = null;
                if (_autoAccentFromWallpaper) RefreshAutoTheme();
            });
        }
        catch { _wallpaperEngineWatcher = null; }
    }

    private void StartAutoThemeTimer()
    {
        _autoThemeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _autoThemeTimer.Tick += (_, _) => { if (_autoAccentFromWallpaper || _nightThemeEnabled) RefreshAutoTheme(); };
        _autoThemeTimer.Start();
        RefreshAutoTheme(force: true);
    }

    /// <summary>Global shortcut (Alt+Space) opens the quick search bar; App registers it.</summary>
    public bool QuickSearchEnabled
    {
        get => _quickSearchEnabled;
        set
        {
            if (_quickSearchEnabled != value)
            {
                _quickSearchEnabled = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>Updates from the GitHub releases (settings › Comportamento); App starts the checks.</summary>
    public UpdateViewModel Updates { get; }

    public bool AutoCheckUpdates
    {
        get => _autoCheckUpdates;
        set
        {
            if (_autoCheckUpdates != value)
            {
                _autoCheckUpdates = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>In-game performance panel over fullscreen apps; App shows and hides the window.</summary>
    public bool ShowGamePerfOverlay
    {
        get => _showGamePerfOverlay;
        set
        {
            if (_showGamePerfOverlay != value)
            {
                _showGamePerfOverlay = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>Line under "Desempenho em jogo" about the FPS permission (Performance Log Users group).</summary>
    public string FpsStatusText =>
        !System.IO.File.Exists(Services.FpsService.ExePath) ? "O FPS não está disponível nesta instalação."
        : Services.FpsService.HasPermission() ? "Também mostra os quadros por segundo (FPS)."
        : Services.FpsService.PermissionPendingSignIn ? "Permissão concedida. Saia e entre de novo na conta do Windows para o FPS aparecer."
        : "Para mostrar o FPS, o Windows precisa de uma permissão que pede a senha de administrador uma vez.";

    public bool CanRequestFpsPermission =>
        System.IO.File.Exists(Services.FpsService.ExePath) && !Services.FpsService.HasPermission() && !Services.FpsService.PermissionPendingSignIn;

    private ICommand? _requestFpsPermissionCommand;
    public ICommand RequestFpsPermissionCommand => _requestFpsPermissionCommand ??= new RelayCommand(async () =>
    {
        if (await Services.FpsService.RequestPermissionAsync()) ShowGamePerfOverlay = true;
        OnPropertyChanged(nameof(FpsStatusText));
        OnPropertyChanged(nameof(CanRequestFpsPermission));
    });

    /// <summary>Shortcut actually registered ("Alt+Espaço", or the fallback), shown in the settings.</summary>
    private string _quickSearchShortcut = "Alt+Espaço";
    public string QuickSearchShortcut
    {
        get => _quickSearchShortcut;
        set { if (_quickSearchShortcut != value) { _quickSearchShortcut = value; OnPropertyChanged(); } }
    }

    public bool AutoGameMode
    {
        get => _autoGameMode;
        set
        {
            if (_autoGameMode != value)
            {
                _autoGameMode = value;
                OnPropertyChanged();
                ApplyGameMode();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    /// <summary>
    /// A fullscreen app (game, video) is in front and game mode is on: telemetry and background queries stop, the
    /// halftone and the dock's focus pulse stop animating, and the dock shows no popups. All of it comes back on exit.
    /// </summary>
    public bool IsGameModeActive => _autoGameMode && _isFullscreenActive;

    private bool _gameModeApplied;

    private void ApplyGameMode()
    {
        bool active = IsGameModeActive;
        if (active == _gameModeApplied) return;
        _gameModeApplied = active;
        WinDock.Controls.Motion.Suspended = active;
        OnPropertyChanged(nameof(IsGameModeActive));
        if (_telemetryTimer == null) return;
        if (active)
        {
            _telemetryTimer.Stop();
        }
        else
        {
            _telemetryTimer.Start();
            _ = RefreshTelemetryAsync(); // catch up right away instead of waiting a tick
        }
    }

    public bool IsDockWidgetsGalleryView
    {
        get => _isDockWidgetsGalleryView;
        set
        {
            if (_isDockWidgetsGalleryView != value)
            {
                _isDockWidgetsGalleryView = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsDockWidgetsListView));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool IsDockWidgetsListView => !IsDockWidgetsGalleryView;

    public bool ShowDesktopHardwareWidget
    {
        get => _showDesktopHardwareWidget;
        set
        {
            if (_showDesktopHardwareWidget != value)
            {
                _showDesktopHardwareWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDesktopMediaWidget
    {
        get => _showDesktopMediaWidget;
        set
        {
            if (_showDesktopMediaWidget != value)
            {
                _showDesktopMediaWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDesktopSteamWidget
    {
        get => _showDesktopSteamWidget;
        set
        {
            if (_showDesktopSteamWidget != value)
            {
                _showDesktopSteamWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDesktopDiscordWidget
    {
        get => _showDesktopDiscordWidget;
        set
        {
            if (_showDesktopDiscordWidget != value)
            {
                _showDesktopDiscordWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDesktopAiWidget
    {
        get => _showDesktopAiWidget;
        set
        {
            if (_showDesktopAiWidget != value)
            {
                _showDesktopAiWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopWidgetsWidthDip
    {
        get => _desktopWidgetsWidthDip;
        set
        {
            double clamped = Math.Clamp(value, 320.0, 600.0);
            if (Math.Abs(_desktopWidgetsWidthDip - clamped) > 0.001)
            {
                _desktopWidgetsWidthDip = clamped;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool IsDesktopWidgetEditMode
    {
        get => _isDesktopWidgetEditMode;
        set
        {
            if (_isDesktopWidgetEditMode != value)
            {
                _isDesktopWidgetEditMode = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopHardwareX
    {
        get => _desktopHardwareX;
        set
        {
            if (Math.Abs(_desktopHardwareX - value) > 0.001)
            {
                _desktopHardwareX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopHardwareY
    {
        get => _desktopHardwareY;
        set
        {
            if (Math.Abs(_desktopHardwareY - value) > 0.001)
            {
                _desktopHardwareY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopHardwareWidth
    {
        get => _desktopHardwareWidth;
        set
        {
            if (Math.Abs(_desktopHardwareWidth - value) > 0.001)
            {
                _desktopHardwareWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopMediaX
    {
        get => _desktopMediaX;
        set
        {
            if (Math.Abs(_desktopMediaX - value) > 0.001)
            {
                _desktopMediaX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopMediaY
    {
        get => _desktopMediaY;
        set
        {
            if (Math.Abs(_desktopMediaY - value) > 0.001)
            {
                _desktopMediaY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopMediaWidth
    {
        get => _desktopMediaWidth;
        set
        {
            if (Math.Abs(_desktopMediaWidth - value) > 0.001)
            {
                _desktopMediaWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopSteamX
    {
        get => _desktopSteamX;
        set
        {
            if (Math.Abs(_desktopSteamX - value) > 0.001)
            {
                _desktopSteamX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopSteamY
    {
        get => _desktopSteamY;
        set
        {
            if (Math.Abs(_desktopSteamY - value) > 0.001)
            {
                _desktopSteamY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopSteamWidth
    {
        get => _desktopSteamWidth;
        set
        {
            if (Math.Abs(_desktopSteamWidth - value) > 0.001)
            {
                _desktopSteamWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopDiscordX
    {
        get => _desktopDiscordX;
        set
        {
            if (Math.Abs(_desktopDiscordX - value) > 0.001)
            {
                _desktopDiscordX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopDiscordY
    {
        get => _desktopDiscordY;
        set
        {
            if (Math.Abs(_desktopDiscordY - value) > 0.001)
            {
                _desktopDiscordY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopDiscordWidth
    {
        get => _desktopDiscordWidth;
        set
        {
            if (Math.Abs(_desktopDiscordWidth - value) > 0.001)
            {
                _desktopDiscordWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopAiX
    {
        get => _desktopAiX;
        set
        {
            if (Math.Abs(_desktopAiX - value) > 0.001)
            {
                _desktopAiX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopAiY
    {
        get => _desktopAiY;
        set
        {
            if (Math.Abs(_desktopAiY - value) > 0.001)
            {
                _desktopAiY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopAiWidth
    {
        get => _desktopAiWidth;
        set
        {
            if (Math.Abs(_desktopAiWidth - value) > 0.001)
            {
                _desktopAiWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDesktopCalendarWidget
    {
        get => _showDesktopCalendarWidget;
        set
        {
            if (_showDesktopCalendarWidget != value)
            {
                _showDesktopCalendarWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDesktopWeatherWidget
    {
        get => _showDesktopWeatherWidget;
        set
        {
            if (_showDesktopWeatherWidget != value)
            {
                _showDesktopWeatherWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopCalendarX
    {
        get => _desktopCalendarX;
        set
        {
            if (Math.Abs(_desktopCalendarX - value) > 0.001)
            {
                _desktopCalendarX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopCalendarY
    {
        get => _desktopCalendarY;
        set
        {
            if (Math.Abs(_desktopCalendarY - value) > 0.001)
            {
                _desktopCalendarY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopCalendarWidth
    {
        get => _desktopCalendarWidth;
        set
        {
            if (Math.Abs(_desktopCalendarWidth - value) > 0.001)
            {
                _desktopCalendarWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopWeatherX
    {
        get => _desktopWeatherX;
        set
        {
            if (Math.Abs(_desktopWeatherX - value) > 0.001)
            {
                _desktopWeatherX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopWeatherY
    {
        get => _desktopWeatherY;
        set
        {
            if (Math.Abs(_desktopWeatherY - value) > 0.001)
            {
                _desktopWeatherY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopWeatherWidth
    {
        get => _desktopWeatherWidth;
        set
        {
            if (Math.Abs(_desktopWeatherWidth - value) > 0.001)
            {
                _desktopWeatherWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public bool ShowDesktopPomodoroWidget
    {
        get => _showDesktopPomodoroWidget;
        set
        {
            if (_showDesktopPomodoroWidget != value)
            {
                _showDesktopPomodoroWidget = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DesktopActiveWidgetsCount));
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopPomodoroX
    {
        get => _desktopPomodoroX;
        set
        {
            if (Math.Abs(_desktopPomodoroX - value) > 0.001)
            {
                _desktopPomodoroX = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopPomodoroY
    {
        get => _desktopPomodoroY;
        set
        {
            if (Math.Abs(_desktopPomodoroY - value) > 0.001)
            {
                _desktopPomodoroY = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public double DesktopPomodoroWidth
    {
        get => _desktopPomodoroWidth;
        set
        {
            if (Math.Abs(_desktopPomodoroWidth - value) > 0.001)
            {
                _desktopPomodoroWidth = value;
                OnPropertyChanged();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public string CurrentTimeText
    {
        get => _currentTimeText;
        private set => SetField(ref _currentTimeText, value);
    }

    public string CurrentSecondsText
    {
        get => _currentSecondsText;
        private set => SetField(ref _currentSecondsText, value);
    }

    public string CurrentDateText
    {
        get => _currentDateText;
        private set => SetField(ref _currentDateText, value);
    }

    public string GreetingText
    {
        get => _greetingText;
        private set => SetField(ref _greetingText, value);
    }

    public HardwareMetrics Hardware
    {
        get => _hardware;
        private set
        {
            _hardware = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CpuPercent));
            OnPropertyChanged(nameof(GpuPercent));
            OnPropertyChanged(nameof(RamPercent));
            OnPropertyChanged(nameof(CpuText));
            OnPropertyChanged(nameof(GpuText));
            OnPropertyChanged(nameof(VramText));
            OnPropertyChanged(nameof(GamePerfText));
            OnPropertyChanged(nameof(RamText));
            OnPropertyChanged(nameof(RamDetailText));
        }
    }

    public double CpuPercent => Math.Clamp(Hardware.CpuPercent, 0, 100);
    public double GpuPercent => Math.Clamp(Hardware.GpuPercent, 0, 100);
    public double RamPercent => Math.Clamp(Hardware.RamPercent, 0, 100);
    public string CpuText => $"{CpuPercent:0}%";
    public string GpuText => Hardware.HasGpuTemperature ? $"{GpuPercent:0}% · {Hardware.GpuTemperatureC:0} °C" : $"{GpuPercent:0}%";
    public string VramText => Hardware.HasVram ? $"{Hardware.VramUsedGb:0.0} / {Hardware.VramTotalGb:0} GB" : "—";

    /// <summary>One line for the in-game performance panel.</summary>
    public string GamePerfText => GamePerfFormat(Hardware);
    public static string GamePerfFormat(HardwareMetrics h, string? fps = null)
    {
        string gpu = h.HasGpuTemperature ? $"GPU {h.GpuPercent:0}%  {h.GpuTemperatureC:0}°C" : $"GPU {h.GpuPercent:0}%";
        string vram = h.HasVram ? $"   VRAM {h.VramUsedGb:0.0}/{h.VramTotalGb:0} GB" : string.Empty;
        string prefix = fps != null ? $"FPS {fps}   " : string.Empty;
        return $"{prefix}CPU {h.CpuPercent:0}%   {gpu}{vram}";
    }
    public string RamText => $"{RamPercent:0}%";
    public string RamDetailText => Hardware.RamTotalGb > 0
        ? $"{Hardware.RamUsedGb:0.0} / {Hardware.RamTotalGb:0.0} GB ({RamPercent:0}%)"
        : $"{RamPercent:0}%";

    public MediaInfo CurrentMedia
    {
        get => _currentMedia;
        private set
        {
            _currentMedia = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasActiveMedia));
            OnPropertyChanged(nameof(IsYouTubeActive));
            OnPropertyChanged(nameof(MediaTitle));
            OnPropertyChanged(nameof(MediaSourceBadge));
            OnPropertyChanged(nameof(MediaSubTitle));
            OnPropertyChanged(nameof(MediaThumbnail));
            OnPropertyChanged(nameof(MediaArtist));
            OnPropertyChanged(nameof(MediaProgressPercent));
            OnPropertyChanged(nameof(IsMediaPlaying));
        }
    }

    public bool HasActiveMedia => CurrentMedia.HasActiveMedia;
    public bool IsYouTubeActive => CurrentMedia.IsYouTube;
    public bool IsMediaPlaying => CurrentMedia.IsPlaying;
    public ImageSource? MediaThumbnail => CurrentMedia.Thumbnail;
    public string MediaArtist => !string.IsNullOrWhiteSpace(CurrentMedia.Artist)
        ? CurrentMedia.Artist
        : (!string.IsNullOrWhiteSpace(CurrentMedia.SourceApp) ? CurrentMedia.SourceApp : string.Empty);
    public double MediaProgressPercent => CurrentMedia.ProgressPercent;
    public string MediaTitle => string.IsNullOrWhiteSpace(CurrentMedia.Title)
        ? "Nenhuma mídia ativa"
        : CurrentMedia.Title;
    public string MediaSourceBadge => CurrentMedia.IsYouTube
        ? "YOUTUBE"
        : (!string.IsNullOrWhiteSpace(CurrentMedia.SourceApp) ? CurrentMedia.SourceApp.ToUpperInvariant() : "MÍDIA");
    public string MediaSubTitle => CurrentMedia.HasActiveMedia
        ? (!string.IsNullOrWhiteSpace(MediaArtist) ? MediaArtist : (CurrentMedia.IsYouTube ? "Reproduzindo no YouTube" : $"Fonte: {CurrentMedia.SourceApp}"))
        : "Use os controles ou abra o YouTube";

    public SteamStatus SteamStatus
    {
        get => _steamStatus;
        private set
        {
            _steamStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSteamRunning));
            OnPropertyChanged(nameof(IsSteamGameRunning));
            OnPropertyChanged(nameof(SteamHeadlineText));
            OnPropertyChanged(nameof(SteamSubText));
            OnPropertyChanged(nameof(HasInstalledGames));
            OnPropertyChanged(nameof(LastPlayedGameTitle));
            OnPropertyChanged(nameof(LastPlayedGameIcon));
            OnPropertyChanged(nameof(LastPlayedGameHeader));
            OnPropertyChanged(nameof(RecentGames));
            OnPropertyChanged(nameof(RecentSteamGame1));
            OnPropertyChanged(nameof(RecentSteamGame2));
            OnPropertyChanged(nameof(RecentSteamGame3));
            OnPropertyChanged(nameof(SteamDownloadTitle));
            OnPropertyChanged(nameof(SteamDownloadIcon));
            OnPropertyChanged(nameof(SteamDownloadStatusText));
            OnPropertyChanged(nameof(SteamDownloadPercent));
            OnPropertyChanged(nameof(SteamSessionStatusText));
            OnPropertyChanged(nameof(SteamPersonaName));
            OnPropertyChanged(nameof(SteamClientIcon));
            OnPropertyChanged(nameof(SteamLargestGameText));
            OnPropertyChanged(nameof(SteamTotalStorageText));
            OnPropertyChanged(nameof(SteamLargestGameIcon));
        }
    }

    public bool IsSteamRunning => SteamStatus.IsRunning;
    public bool IsSteamGameRunning => SteamStatus.RunningAppId > 0 && !string.IsNullOrWhiteSpace(SteamStatus.RunningGameName);
    public bool HasInstalledGames => InstalledGames.Count > 0;
    public string SteamHeadlineText => IsSteamGameRunning
        ? SteamStatus.RunningGameName
        : (SteamStatus.IsRunning ? "Steam Online" : (SteamStatus.IsInstalled ? "Steam Pronto" : "Steam N/D"));
    public string SteamSubText => IsSteamGameRunning
        ? $"Em execução (AppID {SteamStatus.RunningAppId})"
        : $"{InstalledGames.Count} jogo(s) local(is)";

    public SteamGameInfo? SelectedSteamGame
    {
        get => _selectedSteamGame;
        set => SetField(ref _selectedSteamGame, value);
    }

    // Modular Steam Widgets properties (100% real artwork and icons)
    public string LastPlayedGameTitle => SteamStatus.LastPlayedGame?.Name ?? "Nenhum jogo recente";
    public ImageSource? LastPlayedGameIcon => SteamStatus.LastPlayedGame?.IconImage ?? SteamClientIcon;
    public ImageSource? LastPlayedGameHeader => SteamStatus.LastPlayedGame?.HeaderImage ?? LastPlayedGameIcon;

    public IReadOnlyList<SteamGameInfo> RecentGames =>
        InstalledGames.Where(g => g.LastPlayedUnix > 0)
            .OrderByDescending(g => g.LastPlayedUnix)
            .Take(3)
            .ToList() is { Count: > 0 } recent
            ? recent
            : InstalledGames.Take(3).ToList();

    public SteamGameInfo? RecentSteamGame1 => RecentGames.ElementAtOrDefault(0);
    public SteamGameInfo? RecentSteamGame2 => RecentGames.ElementAtOrDefault(1);
    public SteamGameInfo? RecentSteamGame3 => RecentGames.ElementAtOrDefault(2);

    public string SteamDownloadTitle => SteamStatus.ActiveDownloadGame?.Name
        ?? (InstalledGames.Any(g => g.IsDownloading) ? "Baixando..." : "Downloads em dia");
    public ImageSource? SteamDownloadIcon => SteamStatus.ActiveDownloadGame?.IconImage ?? SteamClientIcon;
    public string SteamDownloadStatusText => SteamStatus.ActiveDownloadGame != null
        ? $"{SteamStatus.ActiveDownloadGame.DownloadPercent:0}%"
        : "100%";
    public double SteamDownloadPercent => SteamStatus.ActiveDownloadGame != null
        ? SteamStatus.ActiveDownloadGame.DownloadPercent
        : 100.0;

    public string SteamSessionStatusText => IsSteamGameRunning
        ? $"Jogando {SteamStatus.RunningGameName}"
        : (SteamStatus.IsRunning ? "Online (Pronto)" : (SteamStatus.IsInstalled ? "Pronto para jogar" : "Steam offline"));
    public string SteamPersonaName => !string.IsNullOrWhiteSpace(SteamStatus.PersonaName) ? SteamStatus.PersonaName : "Luckyx";
    public ImageSource? SteamClientIcon => SteamStatus.SteamClientIcon;

    private ImageSource? _discordClientIcon;
    public ImageSource? DiscordClientIcon => _discordClientIcon ??= ResolveDiscordClientIcon();
    public bool HasDiscordClientIcon => DiscordClientIcon != null;

    private static ImageSource? ResolveDiscordClientIcon()
    {
        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string discordBaseDir = Path.Combine(localAppData, "Discord");
            if (Directory.Exists(discordBaseDir))
            {
                var appDirs = Directory.GetDirectories(discordBaseDir, "app-*");
                if (appDirs.Length > 0)
                {
                    var latestAppDir = appDirs.OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase).First();
                    string discordExe = Path.Combine(latestAppDir, "Discord.exe");
                    if (File.Exists(discordExe))
                    {
                        var icon = ExtractIconForPath(discordExe);
                        if (icon != null) return icon;
                    }
                }

                string directExe = Path.Combine(discordBaseDir, "Discord.exe");
                if (File.Exists(directExe))
                {
                    var icon = ExtractIconForPath(directExe);
                    if (icon != null) return icon;
                }
            }
        }
        catch
        {
        }

        return null;
    }

    public string SteamLargestGameText => SteamStatus.LargestGame != null
        ? $"{SteamStatus.LargestGame.Name} ({SteamStatus.LargestGame.SizeFormatted})"
        : "Nenhum jogo instalado";
    public string SteamTotalStorageText => SteamStatus.TotalStorageFormatted;
    public ImageSource? SteamLargestGameIcon => SteamStatus.LargestGame?.IconImage ?? SteamClientIcon;

    public AiUsageSnapshot AiUsage
    {
        get => _aiUsage;
        private set
        {
            _aiUsage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TotalAiInteractionsToday));
            OnPropertyChanged(nameof(AiActiveModelSummary));
            OnPropertyChanged(nameof(AiBadgeText));
            OnPropertyChanged(nameof(HasAiProviders));
            OnPropertyChanged(nameof(AiDockShortText));
            OnPropertyChanged(nameof(AiDockLongText));
        }
    }

    public string AiDockShortText => AiUsage.DockShortText;
    public string AiDockLongText => AiUsage.DockLongText;

    public int TotalAiInteractionsToday => AiUsage.TotalInteractionsToday;
    public string AiActiveModelSummary => string.IsNullOrWhiteSpace(AiUsage.ActiveModelSummary)
        ? "Inativo"
        : AiUsage.ActiveModelSummary;
    public string AiBadgeText => $"{AiUsage.DockLongText} · {AiActiveModelSummary}";
    public bool HasAiProviders => AiProviders.Count > 0;

    public DiscordStatus DiscordStatus
    {
        get => _discordStatus;
        private set
        {
            _discordStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsDiscordRunning));
            OnPropertyChanged(nameof(IsDiscordIpcAvailable));
            OnPropertyChanged(nameof(DiscordActivityText));
            OnPropertyChanged(nameof(DiscordSubText));
            OnPropertyChanged(nameof(DiscordMentionCount));
            OnPropertyChanged(nameof(HasDiscordMentions));
            OnPropertyChanged(nameof(DiscordMentionBadgeText));
            OnPropertyChanged(nameof(DiscordChannelName));
            OnPropertyChanged(nameof(DiscordServerName));
            OnPropertyChanged(nameof(DiscordServerInitials));
            OnPropertyChanged(nameof(IsDiscordInVoice));
            OnPropertyChanged(nameof(DiscordVoiceDurationText));
            OnPropertyChanged(nameof(DiscordVoiceStatusText));
            OnPropertyChanged(nameof(IsDiscordVoiceSpeaking));
            OnPropertyChanged(nameof(IsDiscordMuted));
            OnPropertyChanged(nameof(DiscordIsMuted));
            OnPropertyChanged(nameof(IsDiscordDeafened));
            OnPropertyChanged(nameof(DiscordIsDeafened));
            OnPropertyChanged(nameof(DiscordMuteTooltip));
            OnPropertyChanged(nameof(DiscordDeafenTooltip));
            if (value.DiscordClientIcon != null && _discordClientIcon == null)
            {
                _discordClientIcon = value.DiscordClientIcon;
                OnPropertyChanged(nameof(DiscordClientIcon));
                OnPropertyChanged(nameof(HasDiscordClientIcon));
            }
        }
    }

    public bool IsDiscordRunning => DiscordStatus.IsRunning;
    public bool IsDiscordIpcAvailable => DiscordStatus.IsIpcAvailable;
    public string DiscordActivityText => string.IsNullOrWhiteSpace(DiscordStatus.ActivitySummary)
        ? (DiscordStatus.IsRunning ? "Discord Ativo" : "Offline")
        : DiscordStatus.ActivitySummary;
    public string DiscordSubText => DiscordStatus.IsInVoiceCall
        ? $"Em chamada · {DiscordStatus.VoiceCallDurationFormatted}"
        : (DiscordStatus.IsIpcAvailable
            ? "Rich Presence IPC conectado"
            : (DiscordStatus.IsRunning ? "Processo ativo em 2º plano" : "Clique para abrir o Discord"));

    public int DiscordMentionCount => DiscordStatus.MentionCount;
    public bool HasDiscordMentions => DiscordStatus.MentionCount > 0;
    public string DiscordMentionBadgeText => DiscordStatus.MentionCount > 99 ? "99+" : DiscordStatus.MentionCount.ToString();
    public string DiscordChannelName => string.IsNullOrWhiteSpace(DiscordStatus.ChannelName) ? "#geral" : DiscordStatus.ChannelName;
    public string DiscordServerName => string.IsNullOrWhiteSpace(DiscordStatus.ServerName) ? "Discord" : DiscordStatus.ServerName;
    public string DiscordServerInitials => string.IsNullOrWhiteSpace(DiscordStatus.ServerInitials) ? "DC" : DiscordStatus.ServerInitials;
    public bool IsDiscordInVoice => DiscordStatus.IsInVoiceCall;
    public string DiscordVoiceDurationText => DiscordStatus.IsInVoiceCall ? DiscordStatus.VoiceCallDurationFormatted : "00:00";
    public string DiscordVoiceStatusText => DiscordStatus.IsInVoiceCall ? $"Em call · {DiscordStatus.VoiceCallDurationFormatted}" : "Fora de call";
    public bool IsDiscordVoiceSpeaking => DiscordStatus.IsVoiceSpeaking;
    public bool IsDiscordMuted => DiscordStatus.IsMuted;
    public bool DiscordIsMuted => DiscordStatus.IsMuted;
    public bool IsDiscordDeafened => DiscordStatus.IsDeafened;
    public bool DiscordIsDeafened => DiscordStatus.IsDeafened;
    public string DiscordMuteTooltip => DiscordStatus.IsMuted ? "Microfone Mutado (Clique para Desmutar)" : "Microfone Ativo (Clique para Mutar)";
    public string DiscordDeafenTooltip => DiscordStatus.IsDeafened ? "Áudio Ensurdecido (Clique para Ativar)" : "Áudio Ativo (Clique para Ensurdecer)";

    public SystemTrayStatus SystemTrayStatus
    {
        get => _systemTrayStatus;
        private set
        {
            _systemTrayStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasBattery));
            OnPropertyChanged(nameof(IsEthernet));
            OnPropertyChanged(nameof(IsWifi));
            OnPropertyChanged(nameof(ShowEthernetIcon));
            OnPropertyChanged(nameof(ShowWifiIcon));
            OnPropertyChanged(nameof(IsNetworkConnected));
            OnPropertyChanged(nameof(NetworkName));
            OnPropertyChanged(nameof(NetworkStatusSummary));
            OnPropertyChanged(nameof(BatteryPercent));
            OnPropertyChanged(nameof(IsBatteryCharging));
            OnPropertyChanged(nameof(BatteryStatusSummary));
            OnPropertyChanged(nameof(MasterVolumePercent));
            OnPropertyChanged(nameof(IsMasterMuted));
            OnPropertyChanged(nameof(IsNotMasterMuted));
            OnPropertyChanged(nameof(VolumeStatusSummary));
        }
    }

    public SystemTrayStatus SystemTray => SystemTrayStatus;

    public bool HasBattery => _systemTrayStatus.HasBattery;
    public bool IsEthernet => _systemTrayStatus.IsEthernet;
    public bool IsWifi => _systemTrayStatus.IsWifi;
    public bool ShowEthernetIcon => !_systemTrayStatus.IsWifi;
    public bool ShowWifiIcon => _systemTrayStatus.IsWifi;
    public bool IsNetworkConnected => _systemTrayStatus.IsNetworkConnected;
    public string NetworkName => _systemTrayStatus.NetworkName;
    public string NetworkStatusSummary => _systemTrayStatus.NetworkStatusSummary;
    public int BatteryPercent => _systemTrayStatus.BatteryPercent;
    public bool IsBatteryCharging => _systemTrayStatus.IsCharging;
    public string BatteryStatusSummary => _systemTrayStatus.BatteryStatusSummary;
    public int MasterVolumePercent => _systemTrayStatus.MasterVolumePercent;
    public bool IsMasterMuted => _systemTrayStatus.IsMasterMuted;
    public bool IsNotMasterMuted => !_systemTrayStatus.IsMasterMuted;
    public string VolumeStatusSummary => _systemTrayStatus.VolumeStatusSummary;

    public RecycleBinStatus RecycleBinStatus
    {
        get => _recycleBinStatus;
        private set
        {
            if (_recycleBinStatus.ItemCount != value.ItemCount || _recycleBinStatus.TotalSizeBytes != value.TotalSizeBytes)
            {
                _recycleBinStatus = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsRecycleBinEmpty));
                OnPropertyChanged(nameof(RecycleBinTooltip));
                OnPropertyChanged(nameof(RecycleBinItemCount));
                OnPropertyChanged(nameof(RecycleBinFormattedSize));
            }
        }
    }

    public bool IsRecycleBinEmpty => _recycleBinStatus.IsEmpty;
    public long RecycleBinItemCount => _recycleBinStatus.ItemCount;
    public string RecycleBinFormattedSize => _recycleBinStatus.FormattedSize;

    public string RecycleBinTooltip => IsRecycleBinEmpty
        ? "Lixeira (Vazia)"
        : $"Lixeira: {_recycleBinStatus.ItemCount} {(_recycleBinStatus.ItemCount == 1 ? "item" : "itens")} ({_recycleBinStatus.FormattedSize})";

    // ==========================================
    // Calendar Properties (Folhinha)
    // ==========================================
    public string CalendarDayOfWeekShort
    {
        get => _calendarDayOfWeekShort;
        private set
        {
            if (_calendarDayOfWeekShort != value)
            {
                _calendarDayOfWeekShort = value;
                OnPropertyChanged();
            }
        }
    }

    public string CalendarDayNumber
    {
        get => _calendarDayNumber;
        private set
        {
            if (_calendarDayNumber != value)
            {
                _calendarDayNumber = value;
                OnPropertyChanged();
            }
        }
    }

    public string CalendarMonthShort
    {
        get => _calendarMonthShort;
        private set
        {
            if (_calendarMonthShort != value)
            {
                _calendarMonthShort = value;
                OnPropertyChanged();
            }
        }
    }

    public string CalendarHeaderMonthYear
    {
        get => _calendarHeaderMonthYear;
        private set
        {
            if (_calendarHeaderMonthYear != value)
            {
                _calendarHeaderMonthYear = value;
                OnPropertyChanged();
            }
        }
    }

    public string CalendarFullDateText
    {
        get => _calendarFullDateText;
        private set
        {
            if (_calendarFullDateText != value)
            {
                _calendarFullDateText = value;
                OnPropertyChanged();
            }
        }
    }

    // ==========================================
    // Weather Properties (Clima & Temperatura)
    // ==========================================
    public WeatherStatus Weather
    {
        get => _weatherStatus;
        private set
        {
            if (_weatherStatus.TemperatureC != value.TemperatureC ||
                _weatherStatus.ConditionText != value.ConditionText ||
                _weatherStatus.CityName != value.CityName ||
                _weatherStatus.WeatherIconKind != value.WeatherIconKind)
            {
                _weatherStatus = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(WeatherTemperatureText));
                OnPropertyChanged(nameof(WeatherConditionText));
                OnPropertyChanged(nameof(WeatherIconKind));
                OnPropertyChanged(nameof(WeatherCityText));
                OnPropertyChanged(nameof(WeatherStatusTooltip));
            }
        }
    }

    public string WeatherTemperatureText => $"{Math.Round(_weatherStatus.TemperatureC)}°C";
    public string WeatherConditionText => _weatherStatus.ConditionText;
    public string WeatherIconKind => _weatherStatus.WeatherIconKind;
    public string WeatherCityText => _weatherStatus.CityName;
    public string WeatherStatusTooltip => $"{_weatherStatus.CityName}: {_weatherStatus.ConditionText}, {WeatherTemperatureText}";

    // ==========================================
    // Pomodoro Properties (Temporizador de Foco)
    // ==========================================
    public PomodoroStatus Pomodoro
    {
        get => _pomodoroStatus;
        private set
        {
            _pomodoroStatus = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PomodoroTimeFormatted));
            OnPropertyChanged(nameof(PomodoroProgressPercent));
            OnPropertyChanged(nameof(PomodoroIsRunning));
            OnPropertyChanged(nameof(PomodoroIsPaused));
            OnPropertyChanged(nameof(PomodoroIsFocus));
            OnPropertyChanged(nameof(PomodoroIsBreak));
            OnPropertyChanged(nameof(PomodoroModeLabel));
            OnPropertyChanged(nameof(PomodoroCompletedSessions));
            OnPropertyChanged(nameof(PomodoroIconKind));
            OnPropertyChanged(nameof(PomodoroPlayPauseGlyph));
            OnPropertyChanged(nameof(PomodoroPlayPauseActionText));
            OnPropertyChanged(nameof(PomodoroAccentColorHex));
            OnPropertyChanged(nameof(PomodoroBadgeBgHex));
        }
    }

    public string PomodoroTimeFormatted => _pomodoroStatus.FormattedTime;
    public double PomodoroProgressPercent => _pomodoroStatus.ProgressPercent;
    public bool PomodoroIsRunning => _pomodoroStatus.IsRunning;
    public bool PomodoroIsPaused => _pomodoroStatus.IsPaused;
    public bool PomodoroIsFocus => _pomodoroStatus.IsFocus;
    public bool PomodoroIsBreak => _pomodoroStatus.IsBreak;
    public string PomodoroModeLabel => _pomodoroStatus.ModeLabel;
    public int PomodoroCompletedSessions => _pomodoroStatus.CompletedSessions;
    public string PomodoroIconKind => _pomodoroStatus.IconKind;
    public string PomodoroPlayPauseGlyph => PomodoroIsRunning ? "pause" : "play";
    public string PomodoroPlayPauseActionText => PomodoroIsRunning ? "Pausar" : "Iniciar";
    public string PomodoroAccentColorHex => PomodoroIsBreak ? "#10B981" : "#FF6B4A";
    public string PomodoroBadgeBgHex => PomodoroIsBreak ? "#2A10B981" : "#2AFF6B4A";

    private void MarkActiveTheme()
    {
        foreach (var t in AvailableThemes) t.IsActive = ReferenceEquals(t, _currentTheme);
    }

    public ThemePreset CurrentTheme
    {
        get => _currentTheme;
        set
        {
            if (_currentTheme != value && value != null)
            {
                _currentTheme = value;
                MarkActiveTheme();
                OnPropertyChanged();
                ApplyTheme(value, _currentAccent?.Color);
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public AccentColorOption CurrentAccent
    {
        get => _currentAccent;
        set
        {
            if (_currentAccent != value && value != null)
            {
                _currentAccent = value;
                OnPropertyChanged();
                ApplyTheme(_currentTheme, value.Color);
                SaveAllCustomizationsToDisk();
            }
        }
    }

    private bool _isLightTheme;
    /// <summary>The theme in use is light (dark text). The dock uses it to keep text light over the wallpaper when transparent.</summary>
    public bool IsLightTheme
    {
        get => _isLightTheme;
        private set { if (_isLightTheme != value) { _isLightTheme = value; OnPropertyChanged(); } }
    }

    /// <summary>
    /// Text, stroke, dot-grid and scrollbar tokens: light-on-dark for dark themes (the Tokens.xaml values), dark-on-light
    /// for light ones. Text on accent/badges and text over images (scrims) stay as they are in both.
    /// </summary>
    private static void ApplyTextPalette(ResourceDictionary res, bool light)
    {
        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        var p = light
            ? new (string key, string hex)[]
            {
                ("TextPrimary", "#18181B"), ("TextSecondary", "#52525B"), ("TextMuted", "#6B6B74"),
                ("Stroke", "#1A000000"), ("StrokeStrong", "#2E000000"),
                ("ScrollThumb", "#33000000"), ("ScrollThumbHover", "#55000000"), ("ScrollThumbActive", "#80000000"),
            }
            : new (string key, string hex)[]
            {
                ("TextPrimary", "#EDEDEF"), ("TextSecondary", "#A1A1AA"), ("TextMuted", "#71717A"),
                ("Stroke", "#17FFFFFF"), ("StrokeStrong", "#2BFFFFFF"),
                ("ScrollThumb", "#33FFFFFF"), ("ScrollThumbHover", "#66FFFFFF"), ("ScrollThumbActive", "#99FFFFFF"),
            };
        foreach (var (key, hex) in p)
        {
            res[key + "Brush"] = new SolidColorBrush(C(hex));
            if (key.StartsWith("Text")) res[key + "Color"] = C(hex);
        }
    }

    /// <summary>Darkens a color until its contrast against white reaches <paramref name="ratio"/> (WCAG AA = 4.5).</summary>
    public static Color EnsureContrastOnWhite(Color c, double ratio)
    {
        static double Lin(byte v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        for (int i = 0; i < 40; i++)
        {
            double l = 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
            if (1.05 / (l + 0.05) >= ratio) break;
            c = Color.FromRgb((byte)(c.R * 0.94), (byte)(c.G * 0.94), (byte)(c.B * 0.94));
        }
        return c;
    }

    public void ApplyTheme(ThemePreset theme, Color? customAccent = null)
    {
        try
        {
            var res = Application.Current?.Resources;
            if (res == null) return;

            // Automatic theme: only overrides the user's own choice (the current theme), never a preview of another.
            if (ReferenceEquals(theme, _currentTheme) && !App.IsSnapshotMode)
            {
                if (_nightThemeEnabled && IsNightNow && NightTheme is { } night) theme = night;
                if (_autoAccentFromWallpaper && _wallpaperAccent is Color wall) customAccent = wall;
            }

            Color accent = customAccent ?? theme.DefaultAccent;
            if (theme.IsLight) accent = EnsureContrastOnWhite(accent, 4.5);
            ApplyTextPalette(res, theme.IsLight);
            IsLightTheme = theme.IsLight;

            res["BarBackgroundBrush"] = new SolidColorBrush(theme.BarBackgroundColor);
            res["BarBorderBrush"] = new SolidColorBrush(theme.BarBorderColor);
            res["PillBackgroundBrush"] = new SolidColorBrush(theme.PillBackgroundColor);
            res["PillHoverBrush"] = new SolidColorBrush(theme.PillHoverColor);
            res["PillActiveBrush"] = new SolidColorBrush(theme.PillActiveColor);

            res["WindowBackgroundBrush"] = new SolidColorBrush(theme.WindowBackgroundColor);
            res["WindowCardBrush"] = new SolidColorBrush(theme.WindowCardColor);
            res["WindowCardHoverBrush"] = new SolidColorBrush(theme.PillHoverColor);
            res["WindowBorderBrush"] = new SolidColorBrush(theme.WindowBorderColor);

            res["AccentColorBrush"] = new SolidColorBrush(accent);
            res["AccentCyanBrush"] = new SolidColorBrush(accent);

            // Design tokens (Themes/Tokens.xaml) derived from the theme: surfaces and the soft accent.
            res["AccentColor"] = accent;
            res["AccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(0x26, accent.R, accent.G, accent.B));
            res["SurfaceBrush"] = new SolidColorBrush(theme.WindowCardColor);
            res["SurfaceRaisedBrush"] = new SolidColorBrush(theme.IsLight ? Blend(theme.WindowCardColor, Colors.Black, 0.04) : Blend(theme.WindowCardColor, Colors.White, 0.05));
            res["SurfaceSunkenBrush"] = new SolidColorBrush(Blend(theme.WindowBackgroundColor, theme.WindowCardColor, 0.35));
            res["SurfaceOverlayBrush"] = new SolidColorBrush(Color.FromArgb(0xE6, theme.WindowCardColor.R, theme.WindowCardColor.G, theme.WindowCardColor.B));

            UpdateBarTransparencyResources();
        }
        catch
        {
            // Ignore resource update issues during shutdown
        }
    }

    private static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    public void UpdateBarTransparencyResources()
    {
        try
        {
            var res = Application.Current?.Resources;
            if (res == null) return;

            if (_isBarTransparent)
            {
                res["EffectiveBarBackgroundBrush"] = System.Windows.Media.Brushes.Transparent;
                res["EffectiveBarBorderBrush"] = System.Windows.Media.Brushes.Transparent;
                res["EffectiveBarBorderThickness"] = new Thickness(0);
            }
            else
            {
                var bg = res["BarBackgroundBrush"] as System.Windows.Media.Brush 
                    ?? new SolidColorBrush(_currentTheme?.BarBackgroundColor ?? (Color)ColorConverter.ConvertFromString("#111318"));
                var border = res["BarBorderBrush"] as System.Windows.Media.Brush 
                    ?? new SolidColorBrush(_currentTheme?.BarBorderColor ?? (Color)ColorConverter.ConvertFromString("#223344"));

                res["EffectiveBarBackgroundBrush"] = bg;
                res["EffectiveBarBorderBrush"] = border;
                res["EffectiveBarBorderThickness"] = CurrentEdge == BarEdge.Top 
                    ? new Thickness(0, 0, 0, 1) 
                    : new Thickness(0, 1, 0, 0);
            }
        }
        catch
        {
            // Ignore resource update issues during shutdown
        }
    }

    private void ExecuteApplyTheme(object? parameter)
    {
        if (parameter is ThemePreset theme)
        {
            CurrentTheme = theme;
        }
    }

    private void ExecuteApplyAccent(object? parameter)
    {
        if (parameter is AccentColorOption accent)
        {
            CurrentAccent = accent;
        }
    }

    private void ExecuteResetDesktopWidgetsLayout()
    {
        double screenWidth = SystemParameters.PrimaryScreenWidth > 0 ? SystemParameters.PrimaryScreenWidth : 1920.0;
        double rightColX = Math.Max(30.0, screenWidth - 410.0);

        DesktopHardwareX = rightColX;
        DesktopHardwareY = 30.0;
        DesktopHardwareWidth = 380.0;

        DesktopMediaX = rightColX;
        DesktopMediaY = 290.0;
        DesktopMediaWidth = 380.0;

        DesktopSteamX = 30.0;
        DesktopSteamY = 30.0;
        DesktopSteamWidth = 680.0;

        DesktopDiscordX = rightColX;
        DesktopDiscordY = 490.0;
        DesktopDiscordWidth = 380.0;

        DesktopAiX = rightColX;
        DesktopAiY = 620.0;
        DesktopAiWidth = 380.0;

        DesktopCalendarX = rightColX;
        DesktopCalendarY = 420.0;
        DesktopCalendarWidth = 380.0;

        DesktopWeatherX = rightColX;
        DesktopWeatherY = 560.0;
        DesktopWeatherWidth = 380.0;

        DesktopPomodoroX = rightColX;
        DesktopPomodoroY = 700.0;
        DesktopPomodoroWidth = 380.0;

        SaveAllCustomizationsToDisk();
    }

    /// <summary>
    /// Executes every 500ms:
    /// (1) Checks fullscreen state (excluding WinDock itself)
    /// (2) Updates time and date
    /// (3) Synchronizes OpenWindows and unified DockApps
    /// </summary>
    private void RefreshFastState()
    {
        if (_isDisposed)
        {
            return;
        }

        var now = DateTime.Now;
        CurrentTimeText = now.ToString("HH:mm");
        CurrentSecondsText = now.ToString("ss");
        CurrentDateText = now.ToString("ddd, dd MMM");
        GreetingText = GetGreeting();

        var ptBr = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        CalendarDayOfWeekShort = now.ToString("ddd", ptBr).TrimEnd('.').ToUpperInvariant();
        CalendarDayNumber = now.ToString("dd", ptBr);
        CalendarMonthShort = now.ToString("MMM", ptBr).TrimEnd('.').ToUpperInvariant();
        CalendarHeaderMonthYear = now.ToString("MMMM yyyy", ptBr).ToUpperInvariant();

        string fullDate = now.ToString("dddd, dd 'de' MMMM 'de' yyyy", ptBr);
        if (!string.IsNullOrEmpty(fullDate))
        {
            fullDate = char.ToUpper(fullDate[0]) + fullDate.Substring(1);
        }
        CalendarFullDateText = fullDate;

        // Requirement (3): Fullscreen auto-hide check
        CheckFullscreenState();

        // Live update Discord voice duration if in call
        if (DiscordStatus.IsInVoiceCall)
        {
            OnPropertyChanged(nameof(DiscordVoiceDurationText));
            OnPropertyChanged(nameof(DiscordVoiceStatusText));
        }

        // Requirement (2): Refresh Open Windows & Unified DockApps
        RefreshOpenWindowsAndDockApps();
    }

    /// <summary>
    /// Requirement (3): In fast timer (every 500ms), check if foreground window is fullscreen.
    /// Exclude WinDock handle so the dock itself is not considered fullscreen.
    /// </summary>
    private void CheckFullscreenState()
    {
        bool isFullscreen = false;
        try
        {
            isFullscreen = _windowTrackerService.IsForegroundWindowFullscreen(_excludeWindowHandle);
        }
        catch
        {
            isFullscreen = false;
        }

        IsFullscreenActive = isFullscreen;

        bool desktopForeground = IsDesktopForeground();
        if (desktopForeground && !_wasDesktopForeground && !isFullscreen)
        {
            DesktopActivated?.Invoke(this, EventArgs.Empty);
        }
        else if (!desktopForeground && _wasDesktopForeground)
        {
            DesktopDeactivated?.Invoke(this, EventArgs.Empty);
        }
        _wasDesktopForeground = desktopForeground;
    }

    private static bool IsDesktopForeground()
    {
        try
        {
            IntPtr fg = Win32Interop.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            if (fg == Win32Interop.GetShellWindow()) return true;

            var sb = new System.Text.StringBuilder(64);
            Win32Interop.GetClassName(fg, sb, sb.Capacity);
            string cls = sb.ToString();
            return string.Equals(cls, "Progman", StringComparison.Ordinal) ||
                   string.Equals(cls, "WorkerW", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private void ExecuteShowDesktop()
    {
        SafeInvoke(Win32Interop.ToggleShowDesktop);

        // Re-assert the dock right after the shell finishes raising the desktop (the 500ms poll is a fallback).
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        foreach (int delayMs in new[] { 150, 450 })
        {
            var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(delayMs)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!IsFullscreenActive) DesktopActivated?.Invoke(this, EventArgs.Empty);
            };
            timer.Start();
        }
    }

    /// <summary>
    /// Requirement (2): UNIFIED DOCK APPS.
    /// Combines user-pinned apps and open windows into one unified collection of 1x1 (40x40) items.
    /// If a pinned app is open, merges it into its pinned position with its real icon and active focus indicator.
    /// Preserves custom user order across all 500ms polling ticks.
    /// </summary>
    public void RefreshOpenWindowsAndDockApps()
    {
        if (_isDisposed)
        {
            return;
        }

        IReadOnlyList<AppWindowInfo> windows;
        try
        {
            windows = _windowTrackerService.GetOpenWindows(_excludeWindowHandle);
        }
        catch
        {
            return;
        }

        SyncOpenWindows(windows);

        // Build unified candidate items list
        var pinnedShortcuts = _dockSettingsService.CurrentSettings.PinnedShortcuts;
        var candidates = new List<DockAppItem>();
        var matchedWindowHandles = new HashSet<IntPtr>();

        // A Store update moves packaged apps (Xbox, Dia) to a new versioned folder: follow it and keep the new path.
        bool pinnedPathsRepaired = false;
        foreach (var pinned in pinnedShortcuts)
        {
            string? moved = PackagedAppInterop.ResolveMovedPackagedExecutable(pinned.TargetPath);
            if (moved != null)
            {
                pinned.TargetPath = moved;
                pinnedPathsRepaired = true;
            }
        }
        if (pinnedPathsRepaired) _dockSettingsService.SaveSettings();

        // 1. Process all pinned shortcuts in order
        foreach (var pinned in pinnedShortcuts)
        {
            string? pinnedExe = pinned.TargetPath;
            string cleanPinnedName = Path.GetFileNameWithoutExtension(pinnedExe);

            // Collect all open windows that correspond to this pinned app
            var matchedWindows = new List<AppWindowInfo>();
            foreach (var win in windows)
            {
                if (matchedWindowHandles.Contains(win.Handle))
                {
                    continue;
                }

                if (IsWindowMatchForShortcut(win, pinned))
                {
                    matchedWindows.Add(win);
                }
            }

            foreach (var mw in matchedWindows)
            {
                matchedWindowHandles.Add(mw.Handle);
            }

            var item = CreateDockAppItem();
            item.Title = pinned.Title;
            item.ExecutablePath = pinnedExe;
            item.ProcessName = cleanPinnedName;
            item.IsPinned = true;
            item.ShortcutId = pinned.Id;

            if (matchedWindows.Count > 0)
            {
                var focused = matchedWindows.FirstOrDefault(w => w.IsFocused);
                var activeWin = focused ?? matchedWindows[0];

                if (!string.IsNullOrWhiteSpace(activeWin.Title) && string.IsNullOrWhiteSpace(pinned.Title))
                {
                    item.Title = activeWin.Title;
                }
                if (!string.IsNullOrWhiteSpace(activeWin.ProcessName))
                {
                    item.ProcessName = activeWin.ProcessName;
                }

                item.WindowHandle = activeWin.Handle;
                item.IsOpen = true;
                item.IsFocused = matchedWindows.Any(w => w.IsFocused);
                item.IsMinimized = matchedWindows.All(w => w.IsMinimized);
                item.Icon = activeWin.Icon ?? ExtractIconForPath(pinnedExe);

                foreach (var mw in matchedWindows)
                {
                    item.OpenWindows.Add(mw);
                }
            }
            else
            {
                item.WindowHandle = IntPtr.Zero;
                item.IsOpen = false;
                item.IsFocused = false;
                item.IsMinimized = false;
                item.Icon = ExtractIconForPath(pinnedExe);
            }

            item.NotifyWindowPropertiesChanged();
            candidates.Add(item);
        }

        // 2. Process all open windows that were not already merged with a pinned app,
        // grouped by app identity (same ExecutablePath or same ProcessName)
        var remainingWindows = windows.Where(w => !matchedWindowHandles.Contains(w.Handle)).ToList();
        var groupedUnpinned = new List<List<AppWindowInfo>>();

        foreach (var win in remainingWindows)
        {
            string? exe = !string.IsNullOrWhiteSpace(win.ExecutablePath) ? win.ExecutablePath : TryGetExecutablePath(win.Handle);
            bool addedToGroup = false;

            foreach (var group in groupedUnpinned)
            {
                var rep = group[0];
                string? repExe = !string.IsNullOrWhiteSpace(rep.ExecutablePath) ? rep.ExecutablePath : TryGetExecutablePath(rep.Handle);

                bool match = false;
                if (!string.IsNullOrWhiteSpace(exe) && !string.IsNullOrWhiteSpace(repExe))
                {
                    match = string.Equals(exe, repExe, StringComparison.OrdinalIgnoreCase);
                }
                if (!match && !string.IsNullOrWhiteSpace(win.ProcessName) && !string.IsNullOrWhiteSpace(rep.ProcessName))
                {
                    match = string.Equals(win.ProcessName, rep.ProcessName, StringComparison.OrdinalIgnoreCase);
                }

                if (match)
                {
                    group.Add(win);
                    addedToGroup = true;
                    break;
                }
            }

            if (!addedToGroup)
            {
                groupedUnpinned.Add(new List<AppWindowInfo> { win });
            }
        }

        foreach (var group in groupedUnpinned)
        {
            var focused = group.FirstOrDefault(w => w.IsFocused);
            var activeWin = focused ?? group[0];
            string? exePath = !string.IsNullOrWhiteSpace(activeWin.ExecutablePath) ? activeWin.ExecutablePath : TryGetExecutablePath(activeWin.Handle);
            var icon = group.FirstOrDefault(w => w.Icon != null)?.Icon ?? (exePath != null ? ExtractIconForPath(exePath) : null);

            var item = CreateDockAppItem();
            item.Title = activeWin.Title;
            item.ExecutablePath = exePath;
            item.ProcessName = activeWin.ProcessName;
            item.WindowHandle = activeWin.Handle;
            item.IsOpen = true;
            item.IsFocused = group.Any(w => w.IsFocused);
            item.IsMinimized = group.All(w => w.IsMinimized);
            item.IsPinned = false;
            item.ShortcutId = null;
            item.Icon = icon;

            foreach (var gw in group)
            {
                item.OpenWindows.Add(gw);
            }

            item.NotifyWindowPropertiesChanged();
            candidates.Add(item);
        }

        // 3. Preserve custom order across polling ticks:
        if (_customDockOrderKeys.Count == 0 && DockApps.Count > 0)
        {
            foreach (var app in DockApps)
            {
                _customDockOrderKeys.Add(GetDockAppKey(app));
            }
        }

        var candidateByKey = new Dictionary<string, DockAppItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in candidates)
        {
            string key = GetDockAppKey(c);
            if (!candidateByKey.ContainsKey(key))
            {
                candidateByKey[key] = c;
            }
        }

        var targetItems = new List<DockAppItem>();

        // Place all items with an established custom position
        foreach (var key in _customDockOrderKeys)
        {
            if (candidateByKey.TryGetValue(key, out var item))
            {
                targetItems.Add(item);
                candidateByKey.Remove(key);
            }
        }

        // Append any new candidates (newly opened windows or added pins)
        foreach (var remaining in candidateByKey.Values)
        {
            targetItems.Add(remaining);
        }

        // Synchronize into DockApps collection in-place to avoid visual flickering
        SyncDockApps(targetItems);

        // Also update OpenAppsForPinning (for CustomizationWindow 1-click pinning)
        SyncOpenAppsForPinning(windows, pinnedShortcuts);

        // Synchronize unified interleaved dock strip (apps + visible widgets)
        SyncUnifiedDockStrip();
    }

    private static bool IsWindowMatchForShortcut(AppWindowInfo win, DockShortcut shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut.TargetPath))
        {
            return false;
        }

        // Store/UWP apps pinned as "shell:AppsFolder\<AUMID>": the tracker gives their windows the same path.
        // Never fall through to the file-name rules: "Microsoft.WindowsCalculator_...!App" has no real extension.
        if (PackagedAppInterop.IsAppsFolderPath(shortcut.TargetPath))
        {
            return string.Equals(win.ExecutablePath, shortcut.TargetPath, StringComparison.OrdinalIgnoreCase);
        }

        string cleanShortcutName = Path.GetFileNameWithoutExtension(shortcut.TargetPath);
        if (cleanShortcutName.Equals(win.ProcessName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (shortcut.TargetPath.EndsWith(win.ProcessName + ".exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string? winExe = TryGetExecutablePath(win.Handle);
        if (!string.IsNullOrWhiteSpace(winExe) && string.Equals(winExe, shortcut.TargetPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static string GetDockAppKey(DockAppItem item)
    {
        if (item.IsPinned && !string.IsNullOrWhiteSpace(item.ShortcutId))
        {
            return $"pinned:{item.ShortcutId}";
        }
        if (!string.IsNullOrWhiteSpace(item.ExecutablePath))
        {
            return $"exe:{item.ExecutablePath.ToLowerInvariant()}";
        }
        if (!string.IsNullOrWhiteSpace(item.ProcessName))
        {
            return $"proc:{item.ProcessName.ToLowerInvariant()}";
        }
        if (item.WindowHandle != IntPtr.Zero)
        {
            return $"hwnd:{item.WindowHandle.ToInt64()}";
        }
        return $"title:{item.Title.ToLowerInvariant()}";
    }

    /// <summary>
    /// Requirement (Sprint 6): Unified engine for reordering any dock item (apps or widgets).
    /// </summary>
    public void MoveDockItem(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= DockStripItems.Count || toIndex < 0 || toIndex >= DockStripItems.Count || fromIndex == toIndex)
        {
            return;
        }

        DockStripItems.Move(fromIndex, toIndex);

        _customDockOrderKeys.Clear();
        foreach (var item in DockStripItems)
        {
            _customDockOrderKeys.Add(item.DockOrderKey);
        }

        SyncPinnedOrderFromDockApps();
        SyncDockWidgetsOrderFromStrip();
        SaveAllCustomizationsToDisk();
    }

    public void MoveDockItemLeft(IDockOrderableItem item)
    {
        if (item == null) return;
        int idx = DockStripItems.IndexOf(item);
        if (idx > 0)
        {
            MoveDockItem(idx, idx - 1);
        }
        else if (item is DockWidgetItem widget)
        {
            int wIdx = DockWidgets.IndexOf(widget);
            if (wIdx > 0)
            {
                DockWidgets.Move(wIdx, wIdx - 1);
                SyncUnifiedDockStrip();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public void MoveDockItemRight(IDockOrderableItem item)
    {
        if (item == null) return;
        int idx = DockStripItems.IndexOf(item);
        if (idx >= 0 && idx < DockStripItems.Count - 1)
        {
            MoveDockItem(idx, idx + 1);
        }
        else if (item is DockWidgetItem widget)
        {
            int wIdx = DockWidgets.IndexOf(widget);
            if (wIdx >= 0 && wIdx < DockWidgets.Count - 1)
            {
                DockWidgets.Move(wIdx, wIdx + 1);
                SyncUnifiedDockStrip();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    public void MoveDockApp(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= DockApps.Count || toIndex < 0 || toIndex >= DockApps.Count || fromIndex == toIndex)
        {
            return;
        }

        var source = DockApps[fromIndex];
        var target = DockApps[toIndex];
        int sIdx = DockStripItems.IndexOf(source);
        int tIdx = DockStripItems.IndexOf(target);

        if (sIdx >= 0 && tIdx >= 0 && sIdx != tIdx)
        {
            MoveDockItem(sIdx, tIdx);
        }
        else
        {
            DockApps.Move(fromIndex, toIndex);
            SyncUnifiedDockStrip();
        }
    }

    public void MoveDockAppLeft(DockAppItem item) => MoveDockItemLeft(item);
    public void MoveDockAppRight(DockAppItem item) => MoveDockItemRight(item);

    public void SyncUnifiedDockStrip()
    {
        if (_isDisposed)
        {
            return;
        }

        var activeCandidates = new List<IDockOrderableItem>();
        foreach (var app in DockApps)
        {
            activeCandidates.Add(app);
        }
        foreach (var widget in DockWidgets)
        {
            if (widget.IsVisible)
            {
                activeCandidates.Add(widget);
            }
        }

        var candidateByKey = new Dictionary<string, IDockOrderableItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in activeCandidates)
        {
            candidateByKey[c.DockOrderKey] = c;
        }

        if (_customDockOrderKeys.Count == 0)
        {
            if (DockStripItems.Count > 0)
            {
                foreach (var item in DockStripItems)
                {
                    _customDockOrderKeys.Add(item.DockOrderKey);
                }
            }
            else
            {
                foreach (var item in activeCandidates)
                {
                    _customDockOrderKeys.Add(item.DockOrderKey);
                }
            }
        }

        var orderedStrip = new List<IDockOrderableItem>();

        // 1. Place candidates according to their persistent custom order in _customDockOrderKeys
        foreach (var key in _customDockOrderKeys)
        {
            if (candidateByKey.TryGetValue(key, out var item))
            {
                orderedStrip.Add(item);
                candidateByKey.Remove(key);
            }
        }

        // 2. Any new candidates not yet tracked in _customDockOrderKeys are appended without losing existing keys
        foreach (var remaining in candidateByKey.Values)
        {
            orderedStrip.Add(remaining);
            if (!_customDockOrderKeys.Contains(remaining.DockOrderKey, StringComparer.OrdinalIgnoreCase))
            {
                _customDockOrderKeys.Add(remaining.DockOrderKey);
            }
        }

        SyncDockStripItems(orderedStrip);
    }

    private void SyncDockStripItems(List<IDockOrderableItem> target)
    {
        for (int i = 0; i < target.Count; i++)
        {
            var newItem = target[i];

            int existingIndex = -1;
            for (int j = i; j < DockStripItems.Count; j++)
            {
                if (string.Equals(DockStripItems[j].DockOrderKey, newItem.DockOrderKey, StringComparison.OrdinalIgnoreCase))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex == i)
            {
                if (!ReferenceEquals(DockStripItems[i], newItem))
                {
                    DockStripItems[i] = newItem;
                }
            }
            else if (existingIndex > i)
            {
                DockStripItems.Move(existingIndex, i);
            }
            else
            {
                DockStripItems.Insert(i, newItem);
            }
        }

        while (DockStripItems.Count > target.Count)
        {
            DockStripItems.RemoveAt(DockStripItems.Count - 1);
        }
    }

    private void SyncDockWidgetsOrderFromStrip()
    {
        var widgetOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int order = 0;
        foreach (var item in DockStripItems)
        {
            if (item is DockWidgetItem w)
            {
                widgetOrder[w.Id] = order++;
            }
        }

        if (widgetOrder.Count > 0)
        {
            var sortedWidgets = DockWidgets
                .OrderBy(w => widgetOrder.TryGetValue(w.Id, out int idx) ? idx : int.MaxValue)
                .ToList();

            for (int i = 0; i < sortedWidgets.Count; i++)
            {
                int curIdx = DockWidgets.IndexOf(sortedWidgets[i]);
                if (curIdx != i && curIdx >= 0)
                {
                    DockWidgets.Move(curIdx, i);
                }
            }
        }
    }

    private void SyncPinnedOrderFromDockApps()
    {
        var currentPinned = _dockSettingsService.CurrentSettings.PinnedShortcuts;
        var pinnedMap = currentPinned.ToDictionary(s => s.Id, s => s, StringComparer.OrdinalIgnoreCase);

        var reorderedPinned = new List<DockShortcut>();
        foreach (var app in DockApps)
        {
            if (app.IsPinned && !string.IsNullOrWhiteSpace(app.ShortcutId) && pinnedMap.TryGetValue(app.ShortcutId, out var shortcut))
            {
                reorderedPinned.Add(shortcut);
                pinnedMap.Remove(app.ShortcutId);
            }
        }
        foreach (var remaining in pinnedMap.Values)
        {
            reorderedPinned.Add(remaining);
        }

        currentPinned.Clear();
        currentPinned.AddRange(reorderedPinned);
        _dockSettingsService.SaveSettings();

        SyncPinnedShortcutsFromSettings();
    }

    private DockAppItem CreateDockAppItem()
    {
        return new DockAppItem(
            ExecuteDockAppClick,
            TogglePinApp,
            MoveDockAppLeft,
            MoveDockAppRight,
            onActivateWindow: hwnd => SafeInvoke(() => _windowTrackerService.ActivateWindow(hwnd)),
            onMinimizeWindow: hwnd => SafeInvoke(() => _windowTrackerService.MinimizeWindow(hwnd)));
    }

    private void SyncDockApps(List<DockAppItem> target)
    {
        for (int i = 0; i < target.Count; i++)
        {
            var newItem = target[i];

            int existingIndex = -1;
            for (int j = i; j < DockApps.Count; j++)
            {
                if (CanUpdateInPlace(DockApps[j], newItem))
                {
                    existingIndex = j;
                    break;
                }
            }

            if (existingIndex == i)
            {
                UpdateDockAppProperties(DockApps[i], newItem);
            }
            else if (existingIndex > i)
            {
                DockApps.Move(existingIndex, i);
                UpdateDockAppProperties(DockApps[i], newItem);
            }
            else
            {
                DockApps.Insert(i, newItem);
            }
        }

        while (DockApps.Count > target.Count)
        {
            DockApps.RemoveAt(DockApps.Count - 1);
        }
    }

    private static void UpdateDockAppProperties(DockAppItem existing, DockAppItem newItem)
    {
        existing.Title = newItem.Title;
        existing.ExecutablePath = newItem.ExecutablePath;
        existing.ProcessName = newItem.ProcessName;
        existing.WindowHandle = newItem.WindowHandle;
        existing.IsOpen = newItem.IsOpen;
        existing.IsFocused = newItem.IsFocused;
        existing.IsMinimized = newItem.IsMinimized;
        existing.IsPinned = newItem.IsPinned;
        existing.ShortcutId = newItem.ShortcutId;
        if (newItem.Icon != null)
        {
            existing.Icon = newItem.Icon;
        }

        // Synchronize OpenWindows collection
        existing.OpenWindows.Clear();
        foreach (var w in newItem.OpenWindows)
        {
            existing.OpenWindows.Add(w);
        }
        existing.NotifyWindowPropertiesChanged();
    }

    private static bool CanUpdateInPlace(DockAppItem existing, DockAppItem target)
    {
        if (existing.IsPinned && target.IsPinned && string.Equals(existing.ShortcutId, target.ShortcutId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (existing.WindowHandle != IntPtr.Zero && existing.WindowHandle == target.WindowHandle)
        {
            return true;
        }

        if (existing.OpenWindows.Count > 0 && target.OpenWindows.Count > 0)
        {
            foreach (var ew in existing.OpenWindows)
            {
                if (target.OpenWindows.Any(tw => tw.Handle == ew.Handle))
                {
                    return true;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(existing.ExecutablePath) &&
            string.Equals(existing.ExecutablePath, target.ExecutablePath, StringComparison.OrdinalIgnoreCase) &&
            existing.IsPinned == target.IsPinned)
        {
            return true;
        }

        if (string.Equals(existing.ProcessName, target.ProcessName, StringComparison.OrdinalIgnoreCase) && existing.IsPinned == target.IsPinned)
        {
            return true;
        }

        return false;
    }

    private void SyncOpenWindows(IReadOnlyList<AppWindowInfo> latest)
    {
        for (int i = 0; i < latest.Count; i++)
        {
            var incoming = latest[i];
            if (i < OpenWindows.Count)
            {
                var current = OpenWindows[i];
                if (!AreSameWindowState(current, incoming))
                {
                    OpenWindows[i] = incoming;
                }
            }
            else
            {
                OpenWindows.Add(incoming);
            }
        }

        while (OpenWindows.Count > latest.Count)
        {
            OpenWindows.RemoveAt(OpenWindows.Count - 1);
        }
    }

    private void SyncOpenAppsForPinning(IReadOnlyList<AppWindowInfo> windows, List<DockShortcut> pinned)
    {
        var pinnedPaths = pinned.Select(p => p.TargetPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pinnedNames = pinned.Select(p => Path.GetFileNameWithoutExtension(p.TargetPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < windows.Count; i++)
        {
            var win = windows[i];
            string? exe = !string.IsNullOrWhiteSpace(win.ExecutablePath) ? win.ExecutablePath : TryGetExecutablePath(win.Handle);
            bool isPinned = (!string.IsNullOrWhiteSpace(exe) && pinnedPaths.Contains(exe))
                || pinnedNames.Contains(win.ProcessName);

            if (i < OpenAppsForPinning.Count)
            {
                var existing = OpenAppsForPinning[i];
                if (existing.WindowInfo.Handle == win.Handle)
                {
                    existing.IsPinned = isPinned;
                }
                else
                {
                    OpenAppsForPinning[i] = new OpenAppPinItem(TogglePinOpenAppItem)
                    {
                        WindowInfo = win,
                        ExecutablePath = exe,
                        IsPinned = isPinned
                    };
                }
            }
            else
            {
                OpenAppsForPinning.Add(new OpenAppPinItem(TogglePinOpenAppItem)
                {
                    WindowInfo = win,
                    ExecutablePath = exe,
                    IsPinned = isPinned
                });
            }
        }

        while (OpenAppsForPinning.Count > windows.Count)
        {
            OpenAppsForPinning.RemoveAt(OpenAppsForPinning.Count - 1);
        }
    }

    private static bool AreSameWindowState(AppWindowInfo a, AppWindowInfo b)
    {
        return a.Handle == b.Handle
               && string.Equals(a.Title, b.Title, StringComparison.Ordinal)
               && a.IsFocused == b.IsFocused
               && a.IsMinimized == b.IsMinimized
               && string.Equals(a.ProcessName, b.ProcessName, StringComparison.Ordinal);
    }

    private IntPtr _lastClickedHwnd = IntPtr.Zero;
    private long _lastClickTicks = 0;

    /// <summary>
    /// Requirement (2): Clicking an open app calls ToggleOrActivateWindow(handle),
    /// and clicking a closed pinned app launches its ExecutablePath!
    /// Supports multi-window cycling when app has multiple open windows.
    /// </summary>
    private void ExecuteDockAppClick(DockAppItem item)
    {
        if (item == null) return;

        // If app has multiple open windows:
        if (item.HasMultipleWindows && item.OpenWindows.Count > 0)
        {
            long now = Environment.TickCount64;
            if ((now - _lastClickTicks) < 250)
            {
                return; // Deduplicate simultaneous triggers
            }
            _lastClickTicks = now;

            IntPtr fg = GetForegroundAppWindow();
            int focusedIdx = -1;
            for (int i = 0; i < item.OpenWindows.Count; i++)
            {
                if (item.OpenWindows[i].Handle == fg)
                {
                    focusedIdx = i;
                    break;
                }
            }

            if (focusedIdx >= 0)
            {
                // Current focused window is one of this app's windows -> cycle to the next window!
                int nextIdx = (focusedIdx + 1) % item.OpenWindows.Count;
                IntPtr nextHwnd = item.OpenWindows[nextIdx].Handle;
                _lastClickedHwnd = nextHwnd;
                SafeInvoke(() => _windowTrackerService.ActivateWindow(nextHwnd));
            }
            else
            {
                // None in focus -> activate the most recent / unminimized or first window
                var targetWin = item.OpenWindows.FirstOrDefault(w => !w.IsMinimized) ?? item.OpenWindows[0];
                _lastClickedHwnd = targetWin.Handle;
                SafeInvoke(() => _windowTrackerService.ActivateWindow(targetWin.Handle));
            }

            RefreshFastState();
            return;
        }

        if (item.IsOpen && item.WindowHandle != IntPtr.Zero && Win32Interop.IsWindow(item.WindowHandle))
        {
            long now = Environment.TickCount64;
            if (item.WindowHandle == _lastClickedHwnd && (now - _lastClickTicks) < 250)
            {
                return; // Deduplicate simultaneous triggers within 250ms
            }
            _lastClickedHwnd = item.WindowHandle;
            _lastClickTicks = now;

            IntPtr fg = GetForegroundAppWindow();
            if (fg == item.WindowHandle && !Win32Interop.IsIconic(item.WindowHandle))
            {
                SafeInvoke(() => _windowTrackerService.MinimizeWindow(item.WindowHandle));
            }
            else
            {
                SafeInvoke(() => _windowTrackerService.ActivateWindow(item.WindowHandle));
            }
            RefreshFastState();
        }
        else if (!string.IsNullOrWhiteSpace(item.ExecutablePath))
        {
            // Guard: a single click must never launch the same app twice ("Nova janela" uses its own command).
            long nowLaunch = Environment.TickCount64;
            if (string.Equals(item.ExecutablePath, _lastLaunchedPath, StringComparison.OrdinalIgnoreCase) &&
                (nowLaunch - _lastLaunchTicks) < 1000)
            {
                return;
            }
            _lastLaunchedPath = item.ExecutablePath;
            _lastLaunchTicks = nowLaunch;
            if (!item.IsOpen) item.IsLaunching = true;

            try
            {
                Process.Start(new ProcessStartInfo(item.ExecutablePath)
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // Fallback attempt with process name
                try
                {
                    Process.Start(new ProcessStartInfo(item.ProcessName)
                    {
                        UseShellExecute = true
                    });
                }
                catch
                {
                    // Ignore start error
                }
            }
        }
    }

    /// <summary>
    /// Requirement (2): Pin/unpin that app's ExecutablePath and save to JSON immediately!
    /// </summary>
    public void PinApp(DockAppItem item)
    {
        if (item == null) return;

        string? path = item.ExecutablePath;
        if (string.IsNullOrWhiteSpace(path) && item.WindowHandle != IntPtr.Zero)
        {
            path = TryGetExecutablePath(item.WindowHandle);
            item.ExecutablePath = path;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string oldKey = GetDockAppKey(item);

        var existing = _dockSettingsService.CurrentSettings.PinnedShortcuts
            .FirstOrDefault(s => string.Equals(s.TargetPath, path, StringComparison.OrdinalIgnoreCase));

        if (existing == null)
        {
            var shortcut = new DockShortcut
            {
                Id = Guid.NewGuid().ToString(),
                Title = !string.IsNullOrWhiteSpace(item.Title) ? item.Title : Path.GetFileNameWithoutExtension(path),
                TargetPath = path
            };

            // AddShortcut calls SaveSettings() immediately to persist to dock_settings.json
            _dockSettingsService.AddShortcut(shortcut);
            item.ShortcutId = shortcut.Id;
            item.IsPinned = true;
        }
        else
        {
            item.ShortcutId = existing.Id;
            item.IsPinned = true;
        }

        string newKey = GetDockAppKey(item);
        int keyIdx = _customDockOrderKeys.IndexOf(oldKey);
        if (keyIdx >= 0)
        {
            _customDockOrderKeys[keyIdx] = newKey;
        }

        SyncPinnedOrderFromDockApps();
        SyncPinnedShortcutsFromSettings();
        RefreshFastState();
        SaveAllCustomizationsToDisk();
    }

    /// <summary>
    /// Requirement (2): Unpin app and save to JSON immediately!
    /// </summary>
    public void UnpinApp(DockAppItem item)
    {
        if (item == null) return;

        string oldKey = GetDockAppKey(item);

        if (!string.IsNullOrWhiteSpace(item.ShortcutId))
        {
            _dockSettingsService.RemoveShortcut(item.ShortcutId);
        }
        else if (!string.IsNullOrWhiteSpace(item.ExecutablePath))
        {
            var match = _dockSettingsService.CurrentSettings.PinnedShortcuts
                .FirstOrDefault(s => string.Equals(s.TargetPath, item.ExecutablePath, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                _dockSettingsService.RemoveShortcut(match.Id);
            }
        }

        item.IsPinned = false;
        item.ShortcutId = null;

        if (item.IsOpen && item.WindowHandle != IntPtr.Zero)
        {
            string newKey = GetDockAppKey(item);
            int keyIdx = _customDockOrderKeys.IndexOf(oldKey);
            if (keyIdx >= 0)
            {
                _customDockOrderKeys[keyIdx] = newKey;
            }
        }
        else
        {
            _customDockOrderKeys.Remove(oldKey);
        }

        SyncPinnedOrderFromDockApps();
        SyncPinnedShortcutsFromSettings();
        RefreshFastState();
        SaveAllCustomizationsToDisk();
    }

    public void TogglePinApp(DockAppItem item)
    {
        if (item == null) return;
        if (item.IsPinned)
        {
            UnpinApp(item);
        }
        else
        {
            PinApp(item);
        }
    }

    /// <summary>
    /// Requirement (2): 1-click pinning of open apps inside CustomizationWindow!
    /// </summary>
    public void PinOpenWindow(AppWindowInfo window)
    {
        if (window == null) return;

        string? path = !string.IsNullOrWhiteSpace(window.ExecutablePath) ? window.ExecutablePath : TryGetExecutablePath(window.Handle);
        if (string.IsNullOrWhiteSpace(path)) return;

        var existing = _dockSettingsService.CurrentSettings.PinnedShortcuts
            .FirstOrDefault(s => string.Equals(s.TargetPath, path, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            // Already pinned: unpin and save immediately
            _dockSettingsService.RemoveShortcut(existing.Id);
        }
        else
        {
            // Pin and save immediately
            var shortcut = new DockShortcut
            {
                Id = Guid.NewGuid().ToString(),
                Title = !string.IsNullOrWhiteSpace(window.Title) ? window.Title : Path.GetFileNameWithoutExtension(path),
                TargetPath = path
            };
            _dockSettingsService.AddShortcut(shortcut);
        }

        SyncPinnedShortcutsFromSettings();
        RefreshFastState();
        SaveAllCustomizationsToDisk();
    }

    private void TogglePinOpenAppItem(OpenAppPinItem pinItem)
    {
        if (pinItem == null) return;
        PinOpenWindow(pinItem.WindowInfo);
    }

    private void ExecuteWindowClick(object? parameter)
    {
        if (parameter is AppWindowInfo windowInfo && windowInfo.Handle != IntPtr.Zero)
        {
            SafeInvoke(() => _windowTrackerService.ToggleOrActivateWindow(windowInfo.Handle));
            RefreshFastState();
        }
        else if (parameter is IntPtr handle && handle != IntPtr.Zero)
        {
            SafeInvoke(() => _windowTrackerService.ToggleOrActivateWindow(handle));
            RefreshFastState();
        }
        else if (parameter is DockAppItem dockItem)
        {
            ExecuteDockAppClick(dockItem);
        }
    }

    private void LaunchPinnedShortcut(PinnedShortcutItem shortcut)
    {
        try
        {
            Process.Start(new ProcessStartInfo(shortcut.TargetPath, shortcut.Arguments)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore process start failure
        }
    }

    public void AddShortcut(string name, string targetPath, string arguments = "", string glyph = "app-window")
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return;

        var shortcut = new DockShortcut
        {
            Id = Guid.NewGuid().ToString(),
            Title = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(targetPath) : name,
            TargetPath = targetPath,
            Arguments = arguments
        };

        _dockSettingsService.AddShortcut(shortcut);
        SyncPinnedShortcutsFromSettings();
        RefreshFastState();
        SaveAllCustomizationsToDisk();
    }

    private void ExecuteAddCustomShortcut(object? parameter)
    {
        if (parameter is string path && !string.IsNullOrWhiteSpace(path))
        {
            AddShortcut(Path.GetFileNameWithoutExtension(path), path);
        }
    }

    private void ExecuteRemoveShortcut(object? parameter)
    {
        if (parameter is PinnedShortcutItem item)
        {
            _dockSettingsService.RemoveShortcut(item.Id);
            PinnedShortcuts.Remove(item);
            RefreshFastState();
            SaveAllCustomizationsToDisk();
        }
    }

    private void ExecuteMoveShortcutUp(object? parameter)
    {
        if (parameter is PinnedShortcutItem item)
        {
            int idx = PinnedShortcuts.IndexOf(item);
            if (idx > 0)
            {
                PinnedShortcuts.Move(idx, idx - 1);
                var list = _dockSettingsService.CurrentSettings.PinnedShortcuts;
                var found = list.FirstOrDefault(s => s.Id == item.Id);
                if (found != null)
                {
                    int sIdx = list.IndexOf(found);
                    if (sIdx > 0)
                    {
                        list.RemoveAt(sIdx);
                        list.Insert(sIdx - 1, found);
                        _dockSettingsService.SaveSettings();
                    }
                }
                RefreshFastState();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    private void ExecuteMoveShortcutDown(object? parameter)
    {
        if (parameter is PinnedShortcutItem item)
        {
            int idx = PinnedShortcuts.IndexOf(item);
            if (idx >= 0 && idx < PinnedShortcuts.Count - 1)
            {
                PinnedShortcuts.Move(idx, idx + 1);
                var list = _dockSettingsService.CurrentSettings.PinnedShortcuts;
                var found = list.FirstOrDefault(s => s.Id == item.Id);
                if (found != null)
                {
                    int sIdx = list.IndexOf(found);
                    if (sIdx >= 0 && sIdx < list.Count - 1)
                    {
                        list.RemoveAt(sIdx);
                        list.Insert(sIdx + 1, found);
                        _dockSettingsService.SaveSettings();
                    }
                }
                RefreshFastState();
                SaveAllCustomizationsToDisk();
            }
        }
    }

    private void ExecuteMoveWidgetUp(object? parameter)
    {
        if (parameter is IDockOrderableItem item)
        {
            MoveDockItemLeft(item);
        }
    }

    private void ExecuteMoveWidgetDown(object? parameter)
    {
        if (parameter is IDockOrderableItem item)
        {
            MoveDockItemRight(item);
        }
    }

    /// <summary>The media session (if any) played by a dock app, for the hover preview. Runs off the UI thread.</summary>
    public Task<MediaPlaybackStatus?> FindMediaForAppAsync(string processName) => Task.Run(() =>
    {
        try
        {
            return _mediaIntegrationService.GetActiveSessions()
                .FirstOrDefault(s => MediaIntegrationService.SessionBelongsTo(s.SessionId, processName));
        }
        catch { return null; }
    });

    public async Task<MediaPlaybackStatus?> ControlAppMediaAsync(string sessionId, string processName, MediaSessionCommand command)
    {
        await Task.Run(() => SafeInvoke(() => _mediaIntegrationService.ControlSession(sessionId, command)));
        _ = RefreshMediaImmediateAsync();
        await Task.Delay(350); // let the app publish its new state
        return await FindMediaForAppAsync(processName);
    }

    private void ExecutePlayPause()
    {
        SafeInvoke(_mediaIntegrationService.PlayPause);
        _ = RefreshMediaImmediateAsync();
    }

    private void ExecuteNextTrack()
    {
        SafeInvoke(_mediaIntegrationService.NextTrack);
        _ = RefreshMediaImmediateAsync();
    }

    private void ExecutePreviousTrack()
    {
        SafeInvoke(_mediaIntegrationService.PreviousTrack);
        _ = RefreshMediaImmediateAsync();
    }

    private async Task RefreshMediaImmediateAsync()
    {
        await Task.Delay(250);
        try
        {
            var media = await Task.Run(() => _mediaIntegrationService.GetCurrentMedia());
            if (!_isDisposed)
            {
                CurrentMedia = media;
            }
        }
        catch
        {
            // Ignore transient media errors
        }
    }

    private static void ExecuteOpenYouTube()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://www.youtube.com")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch error
        }
    }

    private void ExecuteLaunchSteamGame(object? parameter)
    {
        if (parameter is SteamGameInfo { IsSteam: false } other)
        {
            SafeInvoke(() => GameLibraryService.Launch(other));
        }
        else if (parameter is SteamGameInfo game && game.AppId > 0)
        {
            SafeInvoke(() => _steamIntegrationService.LaunchGame(game.AppId));
        }
        else if (parameter is int appId && appId > 0)
        {
            SafeInvoke(() => _steamIntegrationService.LaunchGame(appId));
        }
    }

    private void ExecuteLaunchSelectedSteamGame()
    {
        if (SelectedSteamGame is { AppId: > 0 } game)
        {
            SafeInvoke(() => _steamIntegrationService.LaunchGame(game.AppId));
        }
        else
        {
            SafeInvoke(_steamIntegrationService.OpenSteam);
        }
    }

    private void ExecuteLaunchLastPlayedSteamGame()
    {
        if (SteamStatus.LastPlayedGame is { AppId: > 0 } game)
        {
            SafeInvoke(() => _steamIntegrationService.LaunchGame(game.AppId));
        }
        else
        {
            SafeInvoke(_steamIntegrationService.OpenSteam);
        }
    }

    private void ExecuteLaunchRecentSteamGame(int index)
    {
        if (RecentGames.Count > index && RecentGames[index] is { AppId: > 0 } game)
        {
            SafeInvoke(() => _steamIntegrationService.LaunchGame(game.AppId));
        }
        else
        {
            SafeInvoke(_steamIntegrationService.OpenSteam);
        }
    }

    private void ExecuteOpenSteamProtocol(string protocol)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = protocol,
                UseShellExecute = true
            });
        }
        catch
        {
            SafeInvoke(_steamIntegrationService.OpenSteam);
        }
    }

    private void ExecuteToggleNativeTaskbar()
    {
        SafeInvoke(_nativeTaskbarService.ToggleNativeTaskbar);
        OnPropertyChanged(nameof(IsNativeTaskbarHidden));
        OnPropertyChanged(nameof(NativeTaskbarStatusText));
    }

    private void ExecuteToggleBarEdge()
    {
        CurrentEdge = CurrentEdge == BarEdge.Top ? BarEdge.Bottom : BarEdge.Top;
    }

    private static void ExecuteOpenStartMenu()
    {
        Win32Interop.ToggleStartMenu();
    }

    private static void ExecuteOpenWinXMenu()
    {
        Win32Interop.OpenWinXMenu();
    }

    private static void ExecuteOpenQuickSettings()
    {
        Win32Interop.OpenQuickSettings();
    }

    private static void ExecuteOpenNotifications()
    {
        Win32Interop.OpenNotifications();
    }

    private static void ExecuteOpenVolumeMixer()
    {
        Win32Interop.OpenVolumeMixer();
    }

    private static void ExecuteOpenNetworkSettings()
    {
        Win32Interop.OpenNetworkSettings();
    }

    private static void ExecuteOpenTrayOverflow()
    {
        Win32Interop.OpenTrayOverflow();
    }

    private void ExecuteToggleStartButton()
    {
        ShowStartButton = !ShowStartButton;
    }

    private void ExecuteToggleSystemTrayCluster()
    {
        ShowSystemTrayCluster = !ShowSystemTrayCluster;
    }

    private void ExecuteToggleWidgets()
    {
        AreWidgetsVisible = !AreWidgetsVisible;
    }

    private void ExecuteEmptyRecycleBin()
    {
        try
        {
            _recycleBinService.EmptyRecycleBin();
            RecycleBinStatus = _recycleBinService.GetStatus();
        }
        catch
        {
        }
    }

    private void ExecuteOpenRecycleBin()
    {
        try
        {
            _recycleBinService.OpenRecycleBin();
        }
        catch
        {
        }
    }

    private void ExecuteOpenDownloads()
    {
        try
        {
            _recycleBinService.OpenDownloads();
        }
        catch
        {
        }
    }

    private async Task RefreshWeatherManualAsync()
    {
        try
        {
            var updated = await _weatherService.RefreshWeatherAsync();
            Weather = updated;
        }
        catch
        {
        }
    }

    private void ExecuteExitApp()
    {
        // Confirm: the dock menu is easy to misclick and quitting removes the dock until it is started again.
        var answer = System.Windows.MessageBox.Show(
            "Sair do WinDock? A barra do Windows volta até você abrir o WinDock de novo.",
            "WinDock", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        SafeInvoke(_nativeTaskbarService.ShowNativeTaskbar);
        Application.Current?.Shutdown();
    }

    private async Task RefreshTelemetryAsync()
    {
        if (_isDisposed || _isRefreshingTelemetry)
        {
            return;
        }

        _isRefreshingTelemetry = true;
        try
        {
            var snapshot = await Task.Run(() =>
            {
                HardwareMetrics hw;
                try { hw = _hardwareMonitorService.GetCurrentMetrics(); }
                catch { hw = new HardwareMetrics(); }

                MediaInfo media;
                try { media = _mediaIntegrationService.GetCurrentMedia(); }
                catch { media = new MediaInfo(); }

                SteamStatus steam;
                try { steam = _steamIntegrationService.GetStatus(); }
                catch { steam = new SteamStatus(); }

                IReadOnlyList<SteamGameInfo> otherGames;
                try { otherGames = _gameLibrary.GetGames(); }
                catch { otherGames = Array.Empty<SteamGameInfo>(); }

                AiUsageSnapshot ai;
                try { ai = _aiUsageService.GetUsageSnapshot(); }
                catch { ai = new AiUsageSnapshot(); }

                DiscordStatus discord;
                try { discord = _discordStatusService.GetStatus(); }
                catch { discord = new DiscordStatus(); }

                SystemTrayStatus tray;
                try { tray = _systemStatusService.GetSystemTrayStatus(); }
                catch { tray = new SystemTrayStatus(); }

                RecycleBinStatus bin;
                try { bin = _recycleBinService.GetStatus(); }
                catch { bin = new RecycleBinStatus(); }

                WeatherStatus weather;
                try { weather = _weatherService.GetStatus(); }
                catch { weather = new WeatherStatus(); }

                return (hw, media, steam, otherGames, ai, discord, tray, bin, weather);
            });

            if (_isDisposed)
            {
                return;
            }

            Hardware = snapshot.hw;
            CurrentMedia = snapshot.media;
            UpdateSteamState(snapshot.steam, snapshot.otherGames);
            UpdateAiState(snapshot.ai);
            DiscordStatus = snapshot.discord;
            SystemTrayStatus = snapshot.tray;
            RecycleBinStatus = snapshot.bin;
            Weather = snapshot.weather;
            OnPropertyChanged(nameof(IsNativeTaskbarHidden));
            OnPropertyChanged(nameof(NativeTaskbarStatusText));
        }
        finally
        {
            _isRefreshingTelemetry = false;
        }
    }

    /// <summary>Xbox and Epic games shown in the showcase after the Steam ones.</summary>
    private readonly GameLibraryService _gameLibrary = new();

    private void UpdateSteamState(SteamStatus status, IReadOnlyList<SteamGameInfo>? otherGames = null)
    {
        var games = (status.InstalledGames ?? Array.Empty<SteamGameInfo>()).Concat(otherGames ?? Array.Empty<SteamGameInfo>()).ToList();
        bool gamesChanged = games.Count != InstalledGames.Count
                            || !games.Select(g => g.AppId).SequenceEqual(InstalledGames.Select(g => g.AppId));

        if (gamesChanged)
        {
            var previousSelectedId = SelectedSteamGame?.AppId;
            InstalledGames.Clear();
            foreach (var game in games)
            {
                InstalledGames.Add(game);
            }

            SelectedSteamGame = InstalledGames.FirstOrDefault(g => g.AppId == previousSelectedId)
                                ?? InstalledGames.FirstOrDefault();
        }

        SteamStatus = status;
    }

    private void UpdateAiState(AiUsageSnapshot snapshot)
    {
        var providers = snapshot.Providers ?? Array.Empty<AiProviderUsage>();
        AiProviders.Clear();
        foreach (var provider in providers)
        {
            AiProviders.Add(provider);
        }

        AiUsage = snapshot;
    }

    public static ImageSource? ExtractIconForPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        if (IconCache.TryGetValue(path, out var cached) && cached != null)
        {
            return cached;
        }

        long nowMs = Environment.TickCount64;
        if (IconMissTicks.TryGetValue(path, out long missedAt) && nowMs - missedAt < IconMissRetryMs)
        {
            return null;
        }

        try
        {
            var icon = WindowTrackerService.ExtractIcon(path);
            if (icon != null)
            {
                IconCache[path] = icon;
                IconMissTicks.Remove(path);
                return icon;
            }
        }
        catch
        {
            // Ignore icon extraction failure
        }

        // Never permanently cache null for unstarted or uninitialized apps,
        // allowing retry when the application opens or when its path is resolved.
        IconMissTicks[path] = nowMs;
        return null;
    }

    public static string? TryGetExecutablePath(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return null;

        if (ExePathCache.TryGetValue(hWnd, out var cached))
        {
            return cached;
        }

        string? exePath = null;
        try
        {
            Win32Interop.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid > 0)
            {
                IntPtr hProcess = Win32Interop.OpenProcess(Win32Interop.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProcess != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(1024);
                        int size = sb.Capacity;
                        if (Win32Interop.QueryFullProcessImageName(hProcess, 0, sb, ref size) && size > 0)
                        {
                            exePath = sb.ToString();
                        }
                    }
                    finally
                    {
                        Win32Interop.CloseHandle(hProcess);
                    }
                }

                if (string.IsNullOrWhiteSpace(exePath))
                {
                    using var proc = Process.GetProcessById((int)pid);
                    exePath = proc.MainModule?.FileName;
                }
            }
        }
        catch
        {
            // Ignore access errors on system processes
        }

        ExePathCache[hWnd] = exePath;
        return exePath;
    }

    private static void SafeInvoke(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // Prevent integration errors from crashing UI
        }
    }

    private static string GetGreeting()
    {
        int hour = DateTime.Now.Hour;
        return hour switch
        {
            >= 5 and < 12 => "Bom dia",
            >= 12 and < 18 => "Boa tarde",
            _ => "Boa noite"
        };
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    public void Dispose()
    {
        if (_foregroundHook != IntPtr.Zero)
        {
            Win32Interop.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }

        if (_isDisposed)
        {
            return;
        }

        try
        {
            SaveAllCustomizationsToDisk();
        }
        catch { }

        _isDisposed = true;
        _fastTimer.Stop();
        _telemetryTimer.Stop();

        if (_recycleBinService is IDisposable disposableBin)
        {
            disposableBin.Dispose();
        }

        if (_weatherService is IDisposable disposableWeather)
        {
            disposableWeather.Dispose();
        }

        if (_pomodoroService is IDisposable disposablePomodoro)
        {
            disposablePomodoro.Dispose();
        }
    }
}
