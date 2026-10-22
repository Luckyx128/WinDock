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
    private bool _hasUserDraggedPosition;
    private bool _isResizing;
    private Point _resizeStartPoint;
    private double _resizeStartWidth;
    private double _resizeStartLeft;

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

            case Win32Interop.WM_SHOWWINDOW:
                // If wParam == IntPtr.Zero, Explorer is attempting to hide windows during Show Desktop (Win + D).
                // Block the hide command while widgets are enabled so they stay visible on the desktop.
                if (wParam == IntPtr.Zero && _viewModel.AreWidgetsVisible)
                {
                    handled = true;
                    if (Visibility != Visibility.Visible)
                    {
                        Visibility = Visibility.Visible;
                    }
                    Opacity = 1.0;

                    // Ensure window stays visible and non-topmost (never sink to HWND_BOTTOM behind wallpaper)
                    Win32Interop.SetWindowPos(
                        hwnd,
                        Win32Interop.HWND_NOTOPMOST,
                        0,
                        0,
                        0,
                        0,
                        Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE | Win32Interop.SWP_SHOWWINDOW);
                    return IntPtr.Zero;
                }
                break;
        }

        return IntPtr.Zero;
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
        if (_hasUserDraggedPosition)
        {
            PinToDesktopLayer();
            return;
        }

        double screenWidth = SystemParameters.PrimaryScreenWidth;
        double screenHeight = SystemParameters.PrimaryScreenHeight;
        const double rightMargin = 16.0;
        const double verticalMargin = 14.0;

        Left = Math.Max(0, screenWidth - Width - rightMargin);
        Top = edge == BarEdge.Top
            ? barHeightDip + verticalMargin
            : verticalMargin;

        Height = Math.Max(480.0, screenHeight - barHeightDip - (verticalMargin * 2));

        PinToDesktopLayer();
    }

    private void HeaderCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                _hasUserDraggedPosition = true;
                DragMove();
                PinToDesktopLayer();
            }
            catch
            {
                // Ignore DragMove exceptions if mouse button was released quickly
            }
        }
    }

    private void WidgetCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && _viewModel.IsDesktopWidgetEditMode)
        {
            try
            {
                _hasUserDraggedPosition = true;
                DragMove();
                PinToDesktopLayer();
            }
            catch
            {
            }
        }
    }

    private void LeftResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            _isResizing = true;
            _resizeStartPoint = PointToScreen(e.GetPosition(this));
            _resizeStartWidth = _viewModel.DesktopWidgetsWidthDip;
            _resizeStartLeft = Left;
            (sender as UIElement)?.CaptureMouse();
            e.Handled = true;
        }
    }

    private void LeftResizeGrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isResizing && e.LeftButton == MouseButtonState.Pressed)
        {
            Point currentPoint = PointToScreen(e.GetPosition(this));
            double deltaX = _resizeStartPoint.X - currentPoint.X; // Dragging left increases width
            double targetWidth = Math.Clamp(_resizeStartWidth + deltaX, 320.0, 600.0);
            double actualDelta = targetWidth - _resizeStartWidth;

            Left = _resizeStartLeft - actualDelta;
            _viewModel.DesktopWidgetsWidthDip = targetWidth;
            e.Handled = true;
        }
    }

    private void LeftResizeGrip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isResizing)
        {
            _isResizing = false;
            (sender as UIElement)?.ReleaseMouseCapture();
            PinToDesktopLayer();
            e.Handled = true;
        }
    }

    private void ResetPosition_Click(object sender, RoutedEventArgs e)
    {
        _hasUserDraggedPosition = false;
        RepositionForBarEdge(_viewModel.CurrentEdge, _viewModel.BarHeightDip);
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
        if (e.WidthChanged && !_isResizing)
        {
            RepositionForBarEdge(_viewModel.CurrentEdge, _viewModel.BarHeightDip);
        }
    }
}
