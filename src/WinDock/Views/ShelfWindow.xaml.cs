using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WinDock.Interop;
using WinDock.Services;
using Point = System.Windows.Point;

using DragEventArgs = System.Windows.DragEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using DataObject = System.Windows.DataObject;
using DragDropEffects = System.Windows.DragDropEffects;
using DragDrop = System.Windows.DragDrop;

namespace WinDock.Views;

/// <summary>Floating shelf panel: drop things in, drag them back out to any window.</summary>
public partial class ShelfWindow : Window
{
    private readonly ShelfService _shelf;
    private Point _pressPoint;
    private ShelfItem? _pressed;
    private bool _draggingOut;

    /// <summary>Opened because a drag came near (not by a click): hides again if the drag ends with nothing kept.</summary>
    public bool OpenedByDrag { get; set; }

    public ShelfWindow(ShelfService shelf)
    {
        InitializeComponent();
        _shelf = shelf;
        ItemsList.ItemsSource = shelf.Items;
        shelf.Items.CollectionChanged += (_, _) => UpdateState();
        UpdateState();

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => SetHighlight(false);
        Drop += OnDrop;
        SourceInitialized += (_, _) =>
        {
            // Tool window: no taskbar button, no Alt+Tab entry.
            var hwnd = new WindowInteropHelper(this).Handle;
            int ex = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
            Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE, ex | Win32Interop.WS_EX_TOOLWINDOW);
        };
    }

    private void UpdateState()
    {
        int n = _shelf.Items.Count;
        EmptyHint.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = n == 0 ? string.Empty : n == 1 ? "1 item" : $"{n} itens";
        ClearButton.IsEnabled = n > 0;
    }

    /// <summary>
    /// Shows the panel near a point in screen pixels. Above the point when it is in the lower half of its monitor
    /// (dock at the bottom), below otherwise; <paramref name="rightEdge"/> puts it against the monitor's right edge.
    /// </summary>
    public void ShowNear(System.Drawing.Point anchorPx, bool rightEdge)
    {
        if (!IsVisible) Show();
        UpdateLayout();
        var hwnd = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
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
            Win32Interop.SWP_NOSIZE | Win32Interop.SWP_NOACTIVATE);
    }

    /// <summary>The mouse button was released anywhere: a drag that brought the panel up has ended.</summary>
    public void OnGlobalDragEnded()
    {
        SetHighlight(false);
        if (!OpenedByDrag) return;
        OpenedByDrag = false;
        if (_shelf.Items.Count == 0 && !IsMouseOver) Hide();
    }

    // ---------- Drag in ----------

    private void OnDragOver(object sender, DragEventArgs e)
    {
        bool ok = !_draggingOut && ShelfService.CanAccept(e.Data);
        e.Effects = ok ? (e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : DragDropEffects.Link) : DragDropEffects.None;
        SetHighlight(ok);
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        SetHighlight(false);
        if (_draggingOut) return;
        _shelf.Add(e.Data);
        e.Handled = true;
    }

    private void SetHighlight(bool on)
    {
        DropZone.SetResourceReference(Border.BorderBrushProperty, on ? "AccentColorBrush" : "StrokeBrush");
        DropZone.SetResourceReference(Border.BackgroundProperty, on ? "AccentSoftBrush" : "SurfaceSunkenBrush");
    }

    // ---------- Drag out ----------

    private void Tile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = (sender as FrameworkElement)?.DataContext as ShelfItem;
        _pressPoint = e.GetPosition(this);
        if (e.ClickCount == 2 && _pressed != null)
        {
            Open(_pressed.Path);
            _pressed = null;
            e.Handled = true;
        }
    }

    private void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _pressed = null;

    private void Tile_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _pressed;
        _pressed = null;
        var data = new DataObject();
        data.SetFileDropList(new System.Collections.Specialized.StringCollection { item.Path });
        if (item.IsOwnedCopy && item.Path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
        {
            try { data.SetText(File.ReadAllText(item.Path)); } catch { } // dropping into an editor pastes the text
        }

        _draggingOut = true;
        try
        {
            // The target decides move or copy (Explorer: same drive moves, Ctrl copies, Shift moves).
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) { Debug.WriteLine("[Shelf] drag out failed: " + ex.Message); }
        finally { _draggingOut = false; }

        // A move takes the file away: the item leaves the shelf. A copy keeps it.
        _shelf.Prune();
        if (_shelf.Items.Count == 0) Hide();
    }

    // ---------- Buttons ----------

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShelfItem item)
        {
            try { Process.Start("explorer.exe", $"/select,\"{item.Path}\""); } catch { }
        }
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShelfItem item) _shelf.Remove(item);
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e) => _shelf.Clear();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Hide();

    private static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }
}
