using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WinDock.Interop;
using WinDock.Services;

using IDataObject = System.Windows.IDataObject;
using DragDropEffects = System.Windows.DragDropEffects;
using Color = System.Windows.Media.Color;

namespace WinDock.Views;

/// <summary>
/// Owns the shelf (service + panel) and brings the panel up when a drag gets near the dock or the right edge of
/// any monitor. Windows has no global "drag started" event, so a cheap 150 ms poll watches the left mouse button:
/// while it is held and the mouse has moved, a 3 px drop strip sits on the right edge of each monitor. Only a real
/// drag-and-drop raises DragEnter on a strip, which opens the panel there. The strips exist only during that drag,
/// so they never catch normal clicks (a maximized window's scrollbar), and never while a fullscreen app runs.
/// </summary>
public sealed class ShelfController
{
    public ShelfService Shelf { get; } = new();
    private ShelfWindow? _window;
    private readonly DispatcherTimer _poll = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Func<bool> _isSuspended;
    private readonly List<Window> _strips = new();
    private bool _buttonDown, _dragging;
    private POINT _downAt;

    public ShelfController(Func<bool> isSuspended)
    {
        _isSuspended = isSuspended;
        _poll.Tick += (_, _) => Poll();
        _poll.Start();
    }

    private ShelfWindow Window => _window ??= new ShelfWindow(Shelf);

    public bool IsOpen => _window?.IsVisible == true;

    /// <summary>A drag reached the dock: open the panel above (or below) the cursor.</summary>
    public void ShowForDrag()
    {
        if (IsOpen) return;
        GetCursorPos(out var p);
        Window.OpenedByDrag = true;
        Window.ShowNear(new System.Drawing.Point(p.X, p.Y - 12), rightEdge: false);
    }

    /// <summary>Dock button: toggles the panel next to the given screen point (pixels).</summary>
    public void Toggle(System.Drawing.Point anchorPx)
    {
        if (IsOpen) { Window.Hide(); return; }
        Window.OpenedByDrag = false;
        Window.ShowNear(anchorPx, rightEdge: false);
    }

    public int Add(IDataObject data) => Shelf.Add(data);

    private void Poll()
    {
        bool down = (GetAsyncKeyState(0x01 /* VK_LBUTTON */) & 0x8000) != 0;
        if (down && !_buttonDown)
        {
            GetCursorPos(out _downAt);
        }
        else if (down && !_dragging)
        {
            GetCursorPos(out var p);
            if (Math.Abs(p.X - _downAt.X) + Math.Abs(p.Y - _downAt.Y) > 12 && !_isSuspended())
            {
                _dragging = true;
                ShowStrips();
            }
        }
        else if (!down && _buttonDown)
        {
            if (_dragging) { _dragging = false; HideStrips(); }
            _window?.OnGlobalDragEnded();
        }
        _buttonDown = down;
    }

    private void ShowStrips()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        while (_strips.Count < screens.Length) _strips.Add(CreateStrip());
        for (int i = 0; i < _strips.Count; i++)
        {
            var strip = _strips[i];
            if (i >= screens.Length) { strip.Hide(); continue; }
            var b = screens[i].Bounds;
            strip.Show();
            var hwnd = new WindowInteropHelper(strip).Handle;
            Win32Interop.SetWindowPos(hwnd, Win32Interop.HWND_TOPMOST, b.Right - 3, b.Top + b.Height / 4, 3, b.Height / 2,
                Win32Interop.SWP_NOACTIVATE);
        }
    }

    private void HideStrips()
    {
        foreach (var s in _strips) s.Hide();
    }

    private Window CreateStrip()
    {
        var strip = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            // Alpha 1: invisible, but still a hit-test and drop target (a null/Transparent background is not).
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = true,
            AllowDrop = true,
            Width = 3,
            Height = 3,
            Left = -32000,
            Top = -32000,
            Title = "WinDock Shelf Edge",
        };
        strip.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(strip).Handle;
            int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
            Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex | Win32Interop.WS_EX_TOOLWINDOW);
        };
        strip.DragEnter += (_, e) =>
        {
            if (!ShelfService.CanAccept(e.Data)) return;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            GetCursorPos(out var p);
            Window.OpenedByDrag = true;
            Window.ShowNear(new System.Drawing.Point(p.X, p.Y), rightEdge: true);
        };
        return strip;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
}
