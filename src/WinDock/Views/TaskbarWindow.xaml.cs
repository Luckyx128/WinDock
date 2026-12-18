using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinDock.Interop;
using WinDock.Models;
using WinDock.ViewModels;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Button = System.Windows.Controls.Button;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;

using DataFormats = System.Windows.DataFormats;
using DragDropKeyStates = System.Windows.DragDropKeyStates;
namespace WinDock.Views;

public partial class TaskbarWindow : Window
{
    public const double DefaultBarHeightDip = 48.0;
    public double BarHeightDip => _viewModel?.BarHeightDip ?? DefaultBarHeightDip;

    private readonly MainViewModel _viewModel;
    private readonly IAppBarService _appBarService;
    private readonly DesktopWidgetsWindow _widgetsWindow;
    private bool _isBarRegistered;

    private Point _dragStartPoint;
    private IDockOrderableItem? _draggedItem;
    private FrameworkElement? _draggedElement;
    private bool _isDraggingDockItem;

    private bool _isResizingBar;
    private double _resizeStartScreenY;
    private double _resizeStartHeight;

    private WindowPreviewFlyout? _previewFlyout;
    private readonly DispatcherTimer _openPreviewTimer;
    private readonly DispatcherTimer _closePreviewTimer;
    private readonly DispatcherTimer _fullscreenEdgeTimer;
    private bool _revealedOverFullscreen;
    private long _edgeEnteredAt;
    private long _leftDockAt;
    private DockAppItem? _hoveredAppItem;
    private FrameworkElement? _hoveredElement;

    public TaskbarWindow(
        MainViewModel viewModel,
        IAppBarService appBarService,
        DesktopWidgetsWindow widgetsWindow)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _appBarService = appBarService ?? throw new ArgumentNullException(nameof(appBarService));
        _widgetsWindow = widgetsWindow ?? throw new ArgumentNullException(nameof(widgetsWindow));

        _openPreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _openPreviewTimer.Tick += OpenPreviewTimer_Tick;

        _closePreviewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _closePreviewTimer.Tick += ClosePreviewTimer_Tick;

        _fullscreenEdgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _fullscreenEdgeTimer.Tick += FullscreenEdgeTimer_Tick;

        DataContext = _viewModel;

        if (App.Shelf != null)
        {
            App.Shelf.Shelf.Items.CollectionChanged += (_, _) => UpdateShelfBadge();
            UpdateShelfBadge();
        }

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
        Deactivated += (_, _) => ResetDockItemDrag();

        _viewModel.EdgeChanged += OnEdgeChanged;
        _viewModel.BarHeightChanged += OnBarHeightChanged;
        _viewModel.WidgetsVisibilityChanged += OnWidgetsVisibilityChanged;
        _viewModel.FullscreenStateChanged += OnFullscreenStateChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.DesktopActivated += OnDesktopActivated;
        _viewModel.DesktopDeactivated += OnDesktopDeactivated;
    }

    /// <summary>
    /// After "show desktop" is undone, the widgets window (owned by the desktop) would stay above the restored apps;
    /// push it back to the bottom of the z-order, just above the desktop.
    /// </summary>
    private void OnDesktopDeactivated(object? sender, EventArgs e)
    {
        if (!_widgetsWindow.IsLoaded) return;
        IntPtr widgetsHwnd = new WindowInteropHelper(_widgetsWindow).Handle;
        if (widgetsHwnd == IntPtr.Zero) return;

        Win32Interop.SetWindowPos(
            widgetsHwnd,
            Win32Interop.HWND_BOTTOM,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
    }

    /// <summary>
    /// "Show desktop" raises the desktop above normal windows on Windows 11; the widgets window survives because it is
    /// owned by the desktop, the dock is re-placed at HWND_TOPMOST here (without activating it).
    /// </summary>
    private void OnDesktopActivated(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || _viewModel.IsFullscreenActive) return;

        Topmost = true;
        Win32Interop.SetWindowPos(
            hwnd,
            Win32Interop.HWND_TOPMOST,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _viewModel.ExcludeWindowHandle = handle;

        ApplySurfaceMode();
        ApplyDockTextPalette();

        RegisterOrUpdateBar();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RegisterOrUpdateBar();
        _widgetsWindow.RepositionForBarEdge(_viewModel.CurrentEdge, _viewModel.BarHeightDip);
    }

    /// <summary>
    /// Requirement (3): FULLSCREEN AUTO-HIDE FIX.
    /// When true (e.g. fullscreen game or fullscreen YouTube video), send TaskbarWindow to bottom (Topmost = false; HWND_BOTTOM)
    /// so it NEVER stays on top of fullscreen games or videos, while keeping work area reservation intact!
    /// When false, restore TaskbarWindow (Topmost = true; HWND_TOPMOST; RegisterOrUpdateBar()).
    /// </summary>
    private void OnFullscreenStateChanged(object? sender, bool isFullscreen)
    {
        _revealedOverFullscreen = false;
        _edgeEnteredAt = 0;
        _leftDockAt = 0;

        if (isFullscreen)
        {
            LowerBehindFullscreen();
            _fullscreenEdgeTimer.Start();
        }
        else
        {
            _fullscreenEdgeTimer.Stop();
            Topmost = true;
            IntPtr hwnd = GetOrCreateHandle();
            if (hwnd != IntPtr.Zero)
            {
                Win32Interop.SetWindowPos(
                    hwnd,
                    Win32Interop.HWND_TOPMOST,
                    0, 0, 0, 0,
                    Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
            }
            RegisterOrUpdateBar();
        }
    }

    private IntPtr GetOrCreateHandle()
    {
        var helper = new WindowInteropHelper(this);
        return helper.Handle != IntPtr.Zero ? helper.Handle : helper.EnsureHandle();
    }

    private void LowerBehindFullscreen()
    {
        Topmost = false;
        IntPtr hwnd = GetOrCreateHandle();
        if (hwnd == IntPtr.Zero) return;
        Win32Interop.SetWindowPos(
            hwnd,
            Win32Interop.HWND_BOTTOM,
            0, 0, 0, 0,
            Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
    }

    private const long EdgeRevealDelayMs = 350;
    private const long LeaveHideDelayMs = 600;

    /// <summary>
    /// While a fullscreen app (video, borderless game) is in front, the dock waits behind it. Resting the cursor on the
    /// dock's screen edge for a moment brings it over the app, without taking focus; moving away puts it back behind.
    /// Games that lock the cursor never reach the edge, so they are not disturbed.
    /// </summary>
    private void FullscreenEdgeTimer_Tick(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !_viewModel.IsFullscreenActive
            || !Win32Interop.GetCursorPos(out var cursor) || !Win32Interop.GetWindowRect(hwnd, out var bar))
        {
            return;
        }

        long now = Environment.TickCount64;
        bool withinBarSpan = cursor.X >= bar.left && cursor.X < bar.right;

        if (!_revealedOverFullscreen)
        {
            var screen = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
            bool atEdge = withinBarSpan && (_viewModel.CurrentEdge == BarEdge.Top
                ? cursor.Y <= screen.Top + 1
                : cursor.Y >= screen.Bottom - 2);

            if (!atEdge)
            {
                _edgeEnteredAt = 0;
                return;
            }
            if (_edgeEnteredAt == 0) _edgeEnteredAt = now;
            if (now - _edgeEnteredAt < EdgeRevealDelayMs) return;

            _revealedOverFullscreen = true;
            _leftDockAt = 0;
            Topmost = true;
            Win32Interop.SetWindowPos(
                hwnd,
                Win32Interop.HWND_TOPMOST,
                0, 0, 0, 0,
                Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
            return;
        }

        // Revealed: stay while the cursor is on the dock or on one of its popups (window previews, menus).
        bool overDock = withinBarSpan && cursor.Y >= bar.top && cursor.Y < bar.bottom;
        if (!overDock)
        {
            IntPtr root = Win32Interop.GetAncestor(Win32Interop.WindowFromPoint(cursor), Win32Interop.GA_ROOT);
            Win32Interop.GetWindowThreadProcessId(root, out uint pid);
            overDock = pid == (uint)Environment.ProcessId;
        }

        if (overDock)
        {
            _leftDockAt = 0;
            return;
        }
        if (_leftDockAt == 0) _leftDockAt = now;
        if (now - _leftDockAt < LeaveHideDelayMs) return;

        _revealedOverFullscreen = false;
        _edgeEnteredAt = 0;
        LowerBehindFullscreen();
    }

    /// <summary>
    /// The window is NOT layered (AllowsTransparency="False"), so its surface can switch at runtime:
    /// - Solid bar: opaque compositor background, so WPF renders ClearType text (same as the settings window).
    /// - Transparent bar: DWM per-pixel transparency (glass) so only icons/widgets float over the wallpaper; grayscale text.
    /// </summary>
    private void ApplySurfaceMode()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        bool transparent = _viewModel.IsBarTransparent;
        if (HwndSource.FromHwnd(handle) is HwndSource source && source.CompositionTarget != null)
        {
            System.Windows.Media.Color opaque = (TryFindResource("BarBackgroundBrush") as SolidColorBrush)?.Color ?? Colors.Black;
            opaque.A = 255;
            source.CompositionTarget.BackgroundColor = transparent ? Colors.Transparent : opaque;
        }

        Win32Interop.SetDwmPerPixelTransparency(handle, transparent);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsBarTransparent))
        {
            ApplySurfaceMode();
        }
        if (e.PropertyName is nameof(MainViewModel.IsBarTransparent) or nameof(MainViewModel.IsLightTheme))
        {
            ApplyDockTextPalette();
        }
    }

    /// <summary>
    /// Light theme + transparent bar: the strip's text sits on the wallpaper, not on the light bar, so the dock keeps the
    /// light-on-dark text (with the transparent mode's shadow) through window-local overrides. Solid bar: the app's
    /// palette (dark text on the light bar, ClearType).
    /// </summary>
    internal void ApplyDockTextPalette()
    {
        string[] keys = { "TextPrimaryBrush", "TextSecondaryBrush", "TextMutedBrush", "StrokeBrush", "StrokeStrongBrush",
                          "PillBackgroundBrush", "PillHoverBrush", "PillActiveBrush", "SurfaceBrush", "SurfaceRaisedBrush", "SurfaceSunkenBrush" };
        if (_viewModel.IsLightTheme && _viewModel.IsBarTransparent)
        {
            // Floating pills and tiles follow the text: the dark Grafite surfaces, so light text never lands on a light tile.
            string[] dark = { "#EDEDEF", "#C4C4CC", "#A1A1AA", "#17FFFFFF", "#2BFFFFFF",
                              "#1F1F23", "#2A2A2F", "#323238", "#1C1C1F", "#26262A", "#161618" };
            for (int i = 0; i < keys.Length; i++)
                Resources[keys[i]] = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(dark[i]));
        }
        else
        {
            foreach (var k in keys) Resources.Remove(k);
        }
    }

    private void RegisterOrUpdateBar()
    {
        try
        {
            Height = _viewModel.BarHeightDip;
            if (!_isBarRegistered)
            {
                _appBarService.RegisterBar(this, _viewModel.BarHeightDip, _viewModel.CurrentEdge);
                _isBarRegistered = true;
            }
            else
            {
                _appBarService.UpdateBarPosition(this, _viewModel.BarHeightDip, _viewModel.CurrentEdge);
            }
        }
        catch
        {
            // Fallback positioning if AppBar registration fails
            Width = SystemParameters.PrimaryScreenWidth;
            Height = _viewModel.BarHeightDip;
            Left = 0;
            Top = _viewModel.CurrentEdge == BarEdge.Top
                ? 0
                : Math.Max(0, SystemParameters.PrimaryScreenHeight - _viewModel.BarHeightDip);
        }
    }

    private void OnEdgeChanged(object? sender, EventArgs e)
    {
        try
        {
            _appBarService.UpdateBarPosition(this, _viewModel.BarHeightDip, _viewModel.CurrentEdge);
        }
        catch
        {
            Top = _viewModel.CurrentEdge == BarEdge.Top
                ? 0
                : Math.Max(0, SystemParameters.PrimaryScreenHeight - _viewModel.BarHeightDip);
        }

        _widgetsWindow.RepositionForBarEdge(_viewModel.CurrentEdge, _viewModel.BarHeightDip);
    }

    private void OnBarHeightChanged(object? sender, double newHeight)
    {
        try
        {
            Height = newHeight;
            _appBarService.UpdateBarPosition(this, newHeight, _viewModel.CurrentEdge);
            _widgetsWindow.RepositionForBarEdge(_viewModel.CurrentEdge, newHeight);
        }
        catch
        {
            Height = newHeight;
            Top = _viewModel.CurrentEdge == BarEdge.Top
                ? 0
                : Math.Max(0, SystemParameters.PrimaryScreenHeight - newHeight);
        }
    }

    private void OnWidgetsVisibilityChanged(object? sender, EventArgs e)
    {
        if (_viewModel.AreWidgetsVisible)
        {
            _widgetsWindow.Visibility = Visibility.Visible;
            _widgetsWindow.Opacity = 1.0;
            _widgetsWindow.Show();
            _widgetsWindow.RepositionForBarEdge(_viewModel.CurrentEdge, _viewModel.BarHeightDip);
            _widgetsWindow.PinToDesktopLayer();
        }
        else
        {
            _widgetsWindow.Hide();
        }
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            double step = e.Delta > 0 ? 2.0 : -2.0;
            _viewModel.BarHeightDip += step;
            e.Handled = true;
            return;
        }
        base.OnPreviewMouseWheel(e);
    }

    private void DockScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            double step = e.Delta > 0 ? 2.0 : -2.0;
            _viewModel.BarHeightDip += step;
            e.Handled = true;
            return;
        }

        if (DockScrollViewer is null)
        {
            return;
        }

        double offset = DockScrollViewer.HorizontalOffset - (e.Delta * 0.5);
        DockScrollViewer.ScrollToHorizontalOffset(Math.Max(0, offset));
        e.Handled = true;
    }

    private void DockItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _openPreviewTimer.Stop();
        _closePreviewTimer.Stop();
        _previewFlyout?.HidePreview();

        if (sender is FrameworkElement element && element.DataContext is IDockOrderableItem item)
        {
            _dragStartPoint = e.GetPosition(this);
            _draggedItem = item;
            _draggedElement = element;
            _isDraggingDockItem = false;
        }
    }

    private void DockItem_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggedItem == null || _draggedElement == null)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ResetDockItemDrag();
            return;
        }

        Point currentPoint = e.GetPosition(this);
        double diffX = Math.Abs(currentPoint.X - _dragStartPoint.X);
        double diffY = Math.Abs(currentPoint.Y - _dragStartPoint.Y);

        if (!_isDraggingDockItem)
        {
            if (diffX > SystemParameters.MinimumHorizontalDragDistance || diffY > SystemParameters.MinimumVerticalDragDistance)
            {
                _isDraggingDockItem = true;
                _draggedItem.IsDragging = true;
                _draggedElement.CaptureMouse();
            }
        }

        if (_isDraggingDockItem)
        {
            // Hit-test UnifiedDockItemsControl to find if cursor is over another IDockOrderableItem (app or widget)
            if (UnifiedDockItemsControl != null)
            {
                Point ptInItems = e.GetPosition(UnifiedDockItemsControl);
                HitTestResult hitResult = VisualTreeHelper.HitTest(UnifiedDockItemsControl, ptInItems);
                if (hitResult?.VisualHit != null)
                {
                    DependencyObject? current = hitResult.VisualHit;
                    while (current != null && current != UnifiedDockItemsControl)
                    {
                        if (current is FrameworkElement fe && fe.DataContext is IDockOrderableItem targetItem)
                        {
                            if (!ReferenceEquals(targetItem, _draggedItem))
                            {
                                int fromIdx = _viewModel.DockStripItems.IndexOf(_draggedItem);
                                int toIdx = _viewModel.DockStripItems.IndexOf(targetItem);
                                if (fromIdx >= 0 && toIdx >= 0 && fromIdx != toIdx)
                                {
                                    _viewModel.MoveDockItem(fromIdx, toIdx);
                                }
                            }
                            break;
                        }
                        current = VisualTreeHelper.GetParent(current);
                    }
                }
            }

            // Auto-scroll DockScrollViewer if dragging near edges
            if (DockScrollViewer != null)
            {
                Point ptInScroll = e.GetPosition(DockScrollViewer);
                if (ptInScroll.X < 25)
                {
                    DockScrollViewer.ScrollToHorizontalOffset(Math.Max(0, DockScrollViewer.HorizontalOffset - 12));
                }
                else if (ptInScroll.X > DockScrollViewer.ActualWidth - 25)
                {
                    DockScrollViewer.ScrollToHorizontalOffset(DockScrollViewer.HorizontalOffset + 12);
                }
            }
        }
    }

    private void DockItem_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingDockItem)
        {
            // Drag operation finished: swallow event so click is not triggered
            e.Handled = true;
            ResetDockItemDrag();
        }
        else
        {
            ResetDockItemDrag();
            if (sender is FrameworkElement fe)
            {
                if (fe.DataContext is DockAppItem folderItem && Directory.Exists(folderItem.ExecutablePath))
                {
                    // Pinned folder: open its stack (recent files) instead of an Explorer window.
                    ShowFolderStack(folderItem.ExecutablePath!, fe);
                }
                else if (fe.DataContext is DockAppItem app)
                {
                    App.LogDiagnostic($"[PreviewMouseUp] Executing ClickCommand for app: {app.Title}");
                    app.ClickCommand?.Execute(null);
                }
                else if (fe.DataContext is DockWidgetItem widget)
                {
                    if (string.Equals(widget.Id, "clock", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(widget.Id, "calendar", StringComparison.OrdinalIgnoreCase))
                    {
                        App.LogDiagnostic($"[PreviewMouseUp] {widget.Id} widget clicked: opening Windows 11 notifications/calendar");
                        _viewModel.OpenNotificationsCommand?.Execute(null);
                    }
                    else if (string.Equals(widget.Id, "weather", StringComparison.OrdinalIgnoreCase))
                    {
                        App.LogDiagnostic("[PreviewMouseUp] Weather widget clicked: refreshing weather status");
                        _viewModel.RefreshWeatherCommand?.Execute(null);
                    }
                }
            }
        }
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_isDraggingDockItem)
        {
            e.Handled = true;
            ResetDockItemDrag();
            return;
        }
        base.OnPreviewMouseLeftButtonUp(e);
    }

    private void ResetDockItemDrag()
    {
        if (_draggedItem != null)
        {
            _draggedItem.IsDragging = false;
        }

        if (_isDraggingDockItem && _draggedElement != null && _draggedElement.IsMouseCaptured)
        {
            _draggedElement.ReleaseMouseCapture();
        }

        _draggedItem = null;
        _draggedElement = null;
        _isDraggingDockItem = false;
    }

    public void ResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement grip)
        {
            _isResizingBar = true;
            _resizeStartScreenY = PointToScreen(e.GetPosition(this)).Y;
            _resizeStartHeight = _viewModel.BarHeightDip;
            grip.CaptureMouse();
            e.Handled = true;
        }
    }

    public void ResizeGrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isResizingBar || sender is not FrameworkElement grip || !grip.IsMouseCaptured)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            grip.ReleaseMouseCapture();
            _isResizingBar = false;
            return;
        }

        double currentScreenY = PointToScreen(e.GetPosition(this)).Y;
        double deltaPixels = currentScreenY - _resizeStartScreenY;
        double dpiScaleY = VisualTreeHelper.GetDpi(this).DpiScaleY;
        double deltaDip = deltaPixels / (dpiScaleY > 0 ? dpiScaleY : 1.0);

        // If bar is at the bottom, dragging UP (negative delta) increases height!
        // If bar is at the top, dragging DOWN (positive delta) increases height!
        double newHeight = _viewModel.CurrentEdge == BarEdge.Bottom
            ? _resizeStartHeight - deltaDip
            : _resizeStartHeight + deltaDip;

        _viewModel.BarHeightDip = newHeight;
        e.Handled = true;
    }

    public void ResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isResizingBar)
        {
            if (sender is FrameworkElement grip && grip.IsMouseCaptured)
            {
                grip.ReleaseMouseCapture();
            }
            _isResizingBar = false;
            e.Handled = true;
        }
    }

    private void DockAppButton_Click(object sender, RoutedEventArgs e)
    {
        _openPreviewTimer.Stop();
        _closePreviewTimer.Stop();
        _previewFlyout?.HidePreview();

        if (_isDraggingDockItem) return;

        if (sender is FrameworkElement fe && fe.DataContext is DockAppItem app)
        {
            app.ClickCommand?.Execute(null);
        }
    }

    private void DockAppButton_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_isDraggingDockItem) return;

        _closePreviewTimer.Stop();

        if (sender is FrameworkElement element && element.DataContext is DockAppItem app)
        {
            if (app.HasOpenWindow && app.WindowHandle != IntPtr.Zero)
            {
                _hoveredAppItem = app;
                _hoveredElement = element;
                _openPreviewTimer.Stop();
                _openPreviewTimer.Start();
                return;
            }
        }

        _openPreviewTimer.Stop();
        _closePreviewTimer.Start();
    }

    private void DockAppButton_MouseLeave(object sender, MouseEventArgs e)
    {
        _openPreviewTimer.Stop();
        _closePreviewTimer.Stop();
        _closePreviewTimer.Start();
    }

    private void OpenPreviewTimer_Tick(object? sender, EventArgs e)
    {
        _openPreviewTimer.Stop();

        if (_viewModel.IsGameModeActive) return; // game mode: no popups from the dock

        if (_hoveredAppItem == null || _hoveredElement == null)
        {
            return;
        }

        if (!_hoveredAppItem.HasOpenWindow || _hoveredAppItem.WindowHandle == IntPtr.Zero || !_hoveredElement.IsLoaded)
        {
            return;
        }

        try
        {
            Point screenPixels = _hoveredElement.PointToScreen(new Point(0, 0));
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            double buttonLeftDip = screenPixels.X / scaleX;
            double buttonTopDip = screenPixels.Y / scaleY;
            double buttonWidthDip = _hoveredElement.ActualWidth;
            double buttonHeightDip = _hoveredElement.ActualHeight;

            double flyoutWidth = 260.0;
            double flyoutHeight = 190.0;

            double targetX = buttonLeftDip + (buttonWidthDip - flyoutWidth) / 2.0;
            double targetY = _viewModel.CurrentEdge == BarEdge.Top
                ? buttonTopDip + buttonHeightDip + 8.0
                : buttonTopDip - flyoutHeight - 8.0;

            var flyout = GetOrCreatePreviewFlyout();
            var hwnd = _hoveredAppItem.WindowHandle;
            string processName = _hoveredAppItem.ProcessName;
            flyout.ShowPreview(hwnd, _hoveredAppItem.Title, new Point(targetX, targetY), new Size(flyoutWidth, flyoutHeight));
            _previewProcessName = processName;
            _ = AttachPreviewMediaAsync(flyout, hwnd, processName);
        }
        catch
        {
            // Proteção se o elemento estiver temporariamente desanexado da árvore visual
        }
    }

    private string _previewProcessName = string.Empty;

    /// <summary>Adds the media bar to the preview when the hovered app is playing (or paused on) something.</summary>
    private async Task AttachPreviewMediaAsync(WindowPreviewFlyout flyout, IntPtr hwnd, string processName)
    {
        var media = await _viewModel.FindMediaForAppAsync(processName);
        if (flyout.IsVisible) flyout.ShowMedia(media, hwnd);
    }

    private async void PreviewFlyout_MediaCommandRequested(string sessionId, WinDock.Models.MediaSessionCommand command)
    {
        if (_previewFlyout == null) return;
        var hwnd = _previewFlyout.CurrentSourceHwnd;
        var media = await _viewModel.ControlAppMediaAsync(sessionId, _previewProcessName, command);
        if (_previewFlyout.IsVisible) _previewFlyout.ShowMedia(media, hwnd);
    }

    private void ClosePreviewTimer_Tick(object? sender, EventArgs e)
    {
        _closePreviewTimer.Stop();

        if (_previewFlyout != null && _previewFlyout.IsMouseOver)
        {
            return;
        }

        _previewFlyout?.HidePreview();
        _hoveredAppItem = null;
        _hoveredElement = null;
    }

    private WindowPreviewFlyout GetOrCreatePreviewFlyout()
    {
        if (_previewFlyout == null)
        {
            _previewFlyout = new WindowPreviewFlyout();
            _previewFlyout.MouseEnter += PreviewFlyout_MouseEnter;
            _previewFlyout.MediaCommandRequested += PreviewFlyout_MediaCommandRequested;
            _previewFlyout.MouseLeave += PreviewFlyout_MouseLeave;
        }
        return _previewFlyout;
    }

    private void PreviewFlyout_MouseEnter(object sender, MouseEventArgs e)
    {
        _closePreviewTimer.Stop();
    }

    private void PreviewFlyout_MouseLeave(object sender, MouseEventArgs e)
    {
        _closePreviewTimer.Stop();
        _previewFlyout?.HidePreview();
    }

    // ---------- Files dropped on dock icons ----------

    private static string[] DroppedFiles(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f ? f : Array.Empty<string>();

    private static bool CtrlHeld(DragEventArgs e) => (e.KeyStates & DragDropKeyStates.ControlKey) != 0;

    /// <summary>Copy for "open with" and for Ctrl; Move into a folder otherwise (what Explorer shows too).</summary>
    private static DragDropEffects EffectFor(WinDock.Services.DockDropAction action, DragEventArgs e) => action switch
    {
        WinDock.Services.DockDropAction.OpenWith => DragDropEffects.Copy,
        WinDock.Services.DockDropAction.IntoFolder => CtrlHeld(e) ? DragDropEffects.Copy : DragDropEffects.Move,
        _ => DragDropEffects.None,
    };

    private void DockApp_DragOver(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DockAppItem item) return;
        var action = DroppedFiles(e).Length > 0 ? WinDock.Services.DockDropService.Classify(item.ExecutablePath) : WinDock.Services.DockDropAction.None;
        e.Effects = EffectFor(action, e);
        item.IsDropTarget = action != WinDock.Services.DockDropAction.None;
        e.Handled = true;
    }

    private void DockApp_DragLeave(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DockAppItem item) item.IsDropTarget = false;
    }

    private void DockApp_Drop(object sender, DragEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DockAppItem item) return;
        item.IsDropTarget = false;
        try { WinDock.Services.DockDropService.Execute(item.ExecutablePath, DroppedFiles(e), CtrlHeld(e)); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[DockDrop] " + ex.Message); }
        e.Handled = true;
    }

    private void DownloadsButton_DragOver(object sender, DragEventArgs e)
    {
        bool ok = DroppedFiles(e).Length > 0 && WinDock.Services.DockDropService.DownloadsFolder != null;
        e.Effects = ok ? (CtrlHeld(e) ? DragDropEffects.Copy : DragDropEffects.Move) : DragDropEffects.None;
        DownloadsButton.Tag = ok ? "drop" : null; // ShellActionSlotStyle shows the hover pill for Tag="drop"
        e.Handled = true;
    }

    private void DownloadsButton_DragLeave(object sender, DragEventArgs e) => DownloadsButton.Tag = null;

    private void DownloadsButton_Drop(object sender, DragEventArgs e)
    {
        DownloadsButton.Tag = null;
        try { WinDock.Services.DockDropService.Execute(WinDock.Services.DockDropService.DownloadsFolder, DroppedFiles(e), CtrlHeld(e)); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[DockDrop] " + ex.Message); }
        e.Handled = true;
    }

    // ---------- Reorder / pin animations (FLIP) ----------

    private readonly Dictionary<object, double> _itemOffsets = new();
    private bool _itemOffsetsReady;

    /// <summary>
    /// After each layout pass, items that moved slide from their old place (pin, unpin, reorder, apps opening or
    /// closing), and new items appear with a short zoom. Offsets come from the layout (GetOffset), not the render
    /// transform, so a running slide doesn't feed back. Off with Windows' "reduce animations".
    /// </summary>
    private void UnifiedDockItems_LayoutUpdated(object? sender, EventArgs e)
    {
        var gen = UnifiedDockItemsControl.ItemContainerGenerator;
        bool animate = _itemOffsetsReady && _viewModel.AnimationsEnabled && !_isDraggingDockItem;
        var seen = new HashSet<object>();
        foreach (var item in UnifiedDockItemsControl.Items)
        {
            if (gen.ContainerFromItem(item) is not FrameworkElement c || !c.IsLoaded) continue;
            seen.Add(item);
            double x = VisualTreeHelper.GetOffset(c).X;
            if (_itemOffsets.TryGetValue(item, out double old))
            {
                double dx = old - x;
                if (animate && Math.Abs(dx) > 2.5) Slide(c, dx);
            }
            else if (animate)
            {
                Appear(c);
            }
            _itemOffsets[item] = x;
        }
        foreach (var gone in _itemOffsets.Keys.Where(k => !seen.Contains(k)).ToList()) _itemOffsets.Remove(gone);
        if (seen.Count > 0) _itemOffsetsReady = true;
    }

    private static void Slide(FrameworkElement c, double dx)
    {
        if (c.RenderTransform is not TranslateTransform t || t.IsFrozen) c.RenderTransform = t = new TranslateTransform();
        double from = t.X + dx; // continue smoothly if a slide was already running
        t.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
        });
    }

    private static void Appear(FrameworkElement c)
    {
        c.RenderTransformOrigin = new Point(0.5, 0.5);
        var group = new TransformGroup();
        var scale = new ScaleTransform(0.6, 0.6);
        group.Children.Add(scale);
        group.Children.Add(new TranslateTransform());
        c.RenderTransform = group;
        var ease = new System.Windows.Media.Animation.BackEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut, Amplitude = 0.3 };
        var grow = new System.Windows.Media.Animation.DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease };
        grow.Completed += (_, _) => c.RenderTransform = new TranslateTransform();
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow.Clone());
        c.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    // ---------- Folder stacks ----------

    private FolderStackWindow? _folderStack;

    /// <summary>Shows a folder's recent files above (or below) the dock element that was clicked.</summary>
    private void ShowFolderStack(string folder, FrameworkElement anchor)
    {
        if (!Directory.Exists(folder)) return;
        _folderStack ??= new FolderStackWindow();
        if (_folderStack.IsVisible) { _folderStack.Hide(); return; }
        bool atBottom = _viewModel.IsAtBottom;
        var p = anchor.PointToScreen(new Point(anchor.ActualWidth / 2, atBottom ? -6 : anchor.ActualHeight + 6));
        _folderStack.ShowFolder(folder, new System.Drawing.Point((int)p.X, (int)p.Y));
    }

    private void DownloadsButton_Click(object sender, RoutedEventArgs e)
    {
        string? downloads = WinDock.Services.DockDropService.DownloadsFolder;
        if (downloads != null) ShowFolderStack(downloads, DownloadsButton);
        else _viewModel.OpenDownloadsCommand?.Execute(null);
    }

    // ---------- Shelf ----------

    private void UpdateShelfBadge()
    {
        int n = App.Shelf?.Shelf.Items.Count ?? 0;
        ShelfBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfBadgeText.Text = n > 9 ? "9+" : n.ToString();
    }

    /// <summary>A drag from any app reached the dock: bring up the shelf so it can be dropped there.</summary>
    private void Window_DragEnter(object sender, DragEventArgs e)
    {
        if (App.Shelf != null && WinDock.Services.ShelfService.CanAccept(e.Data)) App.Shelf.ShowForDrag();
    }

    private void ShelfButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Shelf == null) return;
        // Anchor at the button's top center (bottom center when the dock is at the top), in screen pixels.
        bool atBottom = _viewModel.IsAtBottom;
        var p = ShelfButton.PointToScreen(new Point(ShelfButton.ActualWidth / 2, atBottom ? -6 : ShelfButton.ActualHeight + 6));
        App.Shelf.Toggle(new System.Drawing.Point((int)p.X, (int)p.Y));
    }

    private void ShelfButton_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = WinDock.Services.ShelfService.CanAccept(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void ShelfButton_Drop(object sender, DragEventArgs e)
    {
        App.Shelf?.Add(e.Data);
        e.Handled = true;
    }

    private void Windows11StartButton_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _viewModel.OpenWinXMenuCommand.Execute(null);
    }

    // Backward-compatibility forwarders
    private void DockAppButton_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DockItem_PreviewMouseLeftButtonDown(sender, e);
    private void DockAppButton_PreviewMouseMove(object sender, MouseEventArgs e) => DockItem_PreviewMouseMove(sender, e);
    private void DockAppButton_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => DockItem_PreviewMouseLeftButtonUp(sender, e);
    private void ResetDockAppDrag() => ResetDockItemDrag();

    private void OnClosed(object? sender, EventArgs e)
    {
        _openPreviewTimer.Stop();
        _closePreviewTimer.Stop();
        if (_previewFlyout != null)
        {
            _previewFlyout.HidePreview();
            _previewFlyout.Close();
            _previewFlyout = null;
        }

        _viewModel.EdgeChanged -= OnEdgeChanged;
        _viewModel.BarHeightChanged -= OnBarHeightChanged;
        _viewModel.WidgetsVisibilityChanged -= OnWidgetsVisibilityChanged;
        _viewModel.FullscreenStateChanged -= OnFullscreenStateChanged;
        _fullscreenEdgeTimer.Stop();
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.DesktopActivated -= OnDesktopActivated;
        _viewModel.DesktopDeactivated -= OnDesktopDeactivated;

        if (_isBarRegistered)
        {
            try
            {
                _appBarService.UnregisterBar(this);
            }
            catch
            {
                // Ignore cleanup failure
            }

            _isBarRegistered = false;
        }

        if (_widgetsWindow.IsLoaded)
        {
            _widgetsWindow.Close();
        }
    }

    /// <summary>
    /// The time sits inside the quick settings button: take the press before the button does, so a click on the time
    /// opens calendar and notifications (Win+N) instead of quick settings (Win+A).
    /// </summary>
    private void TrayClock_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        _viewModel.OpenNotificationsCommand.Execute(null);
    }
}
