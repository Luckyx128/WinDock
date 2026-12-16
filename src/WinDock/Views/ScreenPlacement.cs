using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using WinDock.Interop;

namespace WinDock.Views;

/// <summary>Places popup panels (shelf, folder stacks) next to a point given in screen pixels, on that point's monitor.</summary>
public static class ScreenPlacement
{
    /// <summary>
    /// Above the point when it is in the lower half of its monitor (dock at the bottom), below otherwise;
    /// <paramref name="rightEdge"/> puts the window against the monitor's right edge, centered on the point.
    /// Pixel coordinates (SetWindowPos) so it works across monitors with different scaling.
    /// </summary>
    public static void PlaceNear(Window window, System.Drawing.Point anchorPx, bool rightEdge, bool activate)
    {
        window.UpdateLayout();
        var hwnd = new WindowInteropHelper(window).Handle;
        var dpi = VisualTreeHelper.GetDpi(window);
        int w = (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY);
        var area = System.Windows.Forms.Screen.FromPoint(anchorPx).WorkingArea;

        int x, y;
        if (rightEdge)
        {
            x = area.Right - w;
            y = anchorPx.Y - h / 2;
        }
        else
        {
            x = anchorPx.X - w / 2;
            bool below = anchorPx.Y < area.Top + area.Height / 2;
            y = below ? anchorPx.Y : anchorPx.Y - h;
        }
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - h));
        Win32Interop.SetWindowPos(hwnd, Win32Interop.HWND_TOPMOST, x, y, 0, 0,
            Win32Interop.SWP_NOSIZE | (activate ? 0 : Win32Interop.SWP_NOACTIVATE));
    }
}
