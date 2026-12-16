using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using WinDock.Interop;
using WinDock.Models;
using WinDock.ViewModels;
using Point = System.Windows.Point;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace WinDock.Views;

public partial class DesktopWidgetsWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly IAppBarService _appBarService;

    // Free-form Canvas Card Dragging
    private FrameworkElement? _draggedCard;
    private Point _dragStartPoint;
    private double _cardStartLeft;
    private double _cardStartTop;
    private bool _isDraggingCard;
    private int _highestZIndex = 10;

    public DesktopWidgetsWindow(MainViewModel viewModel, IAppBarService appBarService)
    {
        InitializeComponent();

        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _appBarService = appBarService ?? throw new ArgumentNullException(nameof(appBarService));

        DataContext = _viewModel;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Activated += OnActivated;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        IntPtr hwnd = helper.Handle != IntPtr.Zero ? helper.Handle : helper.EnsureHandle();

        // Install HwndSourceHook to block Win+D minimize and hide commands
        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(DesktopHook);

        // Attach owner to Desktop (Progman / WorkerW) so widgets belong to the desktop shell tier and never minimize
        IntPtr desktopHwnd = Win32Interop.FindDesktopHwnd();
        if (desktopHwnd != IntPtr.Zero)
        {
            Win32Interop.SetWindowLongPtr(hwnd, Win32Interop.GWLP_HWNDPARENT, desktopHwnd);
        }

        RepositionForBarEdge(_viewModel.CurrentEdge, _viewModel.BarHeightDip);
        PinToDesktopLayer();
    }

    private IntPtr DesktopHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32Interop.WM_SYSCOMMAND:
                // Intercept SC_MINIMIZE command (triggered by Win+D or other shell actions)
                if ((wParam.ToInt32() & 0xFFF0) == Win32Interop.SC_MINIMIZE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
                break;

            case Win32Interop.WM_WINDOWPOSCHANGING:
                // Intercept window position / state changes (e.g. Win+D attempting to hide or minimize)
                if (lParam != IntPtr.Zero && _viewModel.AreWidgetsVisible)
                {
                    try
                    {
                        var pos = System.Runtime.InteropServices.Marshal.PtrToStructure<Win32Interop.WINDOWPOS>(lParam);
                        if ((pos.flags & Win32Interop.SWP_HIDEWINDOW) != 0)
                        {
                            // Strip SWP_HIDEWINDOW so Explorer cannot hide widgets on Win+D!
                            pos.flags &= ~Win32Interop.SWP_HIDEWINDOW;
                            System.Runtime.InteropServices.Marshal.StructureToPtr(pos, lParam, true);
                            handled = true;
                        }
                    }
                    catch
                    {
                    }
                }
                break;

            case Win32Interop.WM_SHOWWINDOW:
                // If wParam == IntPtr.Zero, Explorer is attempting to hide windows during Show Desktop (Win + D).
                // Block the hide command while widgets are enabled so they stay visible on the desktop.
                if (wParam == IntPtr.Zero && _viewModel.AreWidgetsVisible)
                {
                    handled = true;
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
                    {
                        if (WindowState != WindowState.Normal)
                        {
                            WindowState = WindowState.Normal;
                        }
                        if (Visibility != Visibility.Visible)
                        {
                            Visibility = Visibility.Visible;
                        }
                        Opacity = 1.0;
                        PinToDesktopLayer();
                    }));
                    return IntPtr.Zero;
                }
                break;
        }

        return IntPtr.Zero;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized && _viewModel.AreWidgetsVisible)
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, new Action(() =>
            {
                WindowState = WindowState.Normal;
                if (Visibility != Visibility.Visible)
                {
                    Visibility = Visibility.Visible;
                }
                Opacity = 1.0;
                PinToDesktopLayer();
            }));
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RepositionForBarEdge(_viewModel.CurrentEdge, _viewModel.BarHeightDip);
        PinToDesktopLayer();
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        // Keep desktop widgets pinned as non-topmost desktop layer
        PinToDesktopLayer();
    }

    public void PinToDesktopLayer()
    {
        try
        {
            if (_viewModel.AreWidgetsVisible)
            {
                if (Visibility != Visibility.Visible)
                {
                    Visibility = Visibility.Visible;
                }
                Opacity = 1.0;
            }
            _appBarService.PinToDesktop(this);
        }
        catch
        {
            // Ignore pin errors during early initialization
        }
    }

    public void RepositionForBarEdge(BarEdge edge, double barHeightDip)
    {
        // Fullscreen Desktop Layer across the primary work area
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        PinToDesktopLayer();
    }

    private void WidgetCard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Only allow dragging when in edit mode to preserve normal click actions on buttons/controls
        if (!_viewModel.IsDesktopWidgetEditMode)
        {
            return;
        }

        if (sender is FrameworkElement card)
        {
            _draggedCard = card;
            _isDraggingCard = true;
            _dragStartPoint = e.GetPosition(DesktopCanvas);

            _cardStartLeft = Canvas.GetLeft(card);
            _cardStartTop = Canvas.GetTop(card);

            if (double.IsNaN(_cardStartLeft)) _cardStartLeft = 0;
            if (double.IsNaN(_cardStartTop)) _cardStartTop = 0;

            // Bring active card to the front of the canvas
            _highestZIndex++;
            System.Windows.Controls.Panel.SetZIndex(card, _highestZIndex);

            card.CaptureMouse();
            e.Handled = true;
        }
    }

    private void WidgetCard_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDraggingCard && _draggedCard != null && e.LeftButton == MouseButtonState.Pressed)
        {
            Point currentPoint = e.GetPosition(DesktopCanvas);
            double deltaX = currentPoint.X - _dragStartPoint.X;
            double deltaY = currentPoint.Y - _dragStartPoint.Y;

            double targetLeft = _cardStartLeft + deltaX;
            double targetTop = _cardStartTop + deltaY;

            // Snap-to-Grid (20px intervals)
            double snappedLeft = Math.Round(targetLeft / 20.0) * 20.0;
            double snappedTop = Math.Round(targetTop / 20.0) * 20.0;

            // Keep within visible screen boundaries (with 10px padding)
            double cardWidth = _draggedCard.ActualWidth > 0 ? _draggedCard.ActualWidth : 380.0;
            double cardHeight = _draggedCard.ActualHeight > 0 ? _draggedCard.ActualHeight : 200.0;
            double maxLeft = Math.Max(10.0, ActualWidth - cardWidth - 10.0);
            double maxTop = Math.Max(10.0, ActualHeight - cardHeight - 10.0);

            double finalLeft = Math.Clamp(snappedLeft, 10.0, maxLeft);
            double finalTop = Math.Clamp(snappedTop, 10.0, maxTop);

            // Use SetCurrentValue to preserve TwoWay XAML DataBindings per AGENTS.md Rule 4
            _draggedCard.SetCurrentValue(Canvas.LeftProperty, finalLeft);
            _draggedCard.SetCurrentValue(Canvas.TopProperty, finalTop);

            UpdateWidgetCoordinates(_draggedCard.Tag as string, finalLeft, finalTop);
            e.Handled = true;
        }
    }

    private void WidgetCard_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingCard)
        {
            if (_draggedCard != null)
            {
                double finalLeft = Canvas.GetLeft(_draggedCard);
                double finalTop = Canvas.GetTop(_draggedCard);
                UpdateWidgetCoordinates(_draggedCard.Tag as string, finalLeft, finalTop);

                _draggedCard.ReleaseMouseCapture();
            }

            _isDraggingCard = false;
            _draggedCard = null;

            // Ensure coordinates are persistently saved to disk immediately
            _viewModel.SaveAllCustomizationsToDisk();

            PinToDesktopLayer();
            e.Handled = true;
        }
    }

    private void UpdateWidgetCoordinates(string? tag, double left, double top)
    {
        if (string.IsNullOrEmpty(tag)) return;

        switch (tag)
        {
            case "Hardware":
                _viewModel.DesktopHardwareX = left;
                _viewModel.DesktopHardwareY = top;
                break;
            case "Media":
                _viewModel.DesktopMediaX = left;
                _viewModel.DesktopMediaY = top;
                break;
            case "Steam":
                _viewModel.DesktopSteamX = left;
                _viewModel.DesktopSteamY = top;
                break;
            case "Discord":
                _viewModel.DesktopDiscordX = left;
                _viewModel.DesktopDiscordY = top;
                break;
            case "Ai":
                _viewModel.DesktopAiX = left;
                _viewModel.DesktopAiY = top;
                break;
            case "Calendar":
                _viewModel.DesktopCalendarX = left;
                _viewModel.DesktopCalendarY = top;
                break;
            case "Weather":
                _viewModel.DesktopWeatherX = left;
                _viewModel.DesktopWeatherY = top;
                break;
            case "Halftone":
                _viewModel.Halftone.X = left;
                _viewModel.Halftone.Y = top;
                break;
            case "Pomodoro":
                _viewModel.DesktopPomodoroX = left;
                _viewModel.DesktopPomodoroY = top;
                break;
        }
    }

    private void SteamScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer scroller)
        {
            scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - (e.Delta * 0.6));
            e.Handled = true;
        }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        PinToDesktopLayer();
    }
}
