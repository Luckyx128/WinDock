using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using WinDock.Services;
using DataObject = System.Windows.DataObject;
using DragDrop = System.Windows.DragDrop;
using DragDropEffects = System.Windows.DragDropEffects;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace WinDock.Views;

/// <summary>
/// Folder stack (like the Mac dock's stacks): the most recent files of a folder in a grid. Click opens a file,
/// dragging takes it out to any window (the target moves or copies it), "Abrir no Explorador" opens the folder.
/// Closes when it loses focus.
/// </summary>
public partial class FolderStackWindow : Window
{
    public const int MaxItems = 30;

    private string _folder = string.Empty;
    private Point _pressPoint;
    private ShelfItem? _pressed;
    private bool _dragged;

    public FolderStackWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => { if (!_dragging) Hide(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
    }

    private bool _dragging;

    /// <summary>Most recent entries of a folder (files and subfolders, hidden/system ones skipped), newest first.</summary>
    public static List<ShelfItem> RecentEntries(string folder, int max = MaxItems)
    {
        try
        {
            return new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Where(i => (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderByDescending(i => i.LastWriteTimeUtc)
                .Take(max)
                .Select(i => new ShelfItem { Path = i.FullName })
                .ToList();
        }
        catch { return new List<ShelfItem>(); }
    }

    /// <summary>Loads the folder and shows the stack next to <paramref name="anchorPx"/> (screen pixels).</summary>
    public void ShowFolder(string folder, System.Drawing.Point anchorPx)
    {
        _folder = folder;
        FolderTitle.Text = Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? name : folder;
        Reload();
        if (!IsVisible) Show();
        ScreenPlacement.PlaceNear(this, anchorPx, rightEdge: false, activate: true);
        Activate();
    }

    private void Reload()
    {
        var items = RecentEntries(_folder);
        ItemsList.ItemsSource = items;
        EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = items.Count >= MaxItems ? $"{MaxItems} mais recentes" : items.Count == 1 ? "1 item" : $"{items.Count} itens";
    }

    private void Tile_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = (sender as FrameworkElement)?.DataContext as ShelfItem;
        _pressPoint = e.GetPosition(this);
        _dragged = false;
    }

    private void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // A click (no drag) opens the file, like the Mac stack.
        if (_pressed != null && !_dragged)
        {
            try { Process.Start(new ProcessStartInfo(_pressed.Path) { UseShellExecute = true }); } catch { }
            Hide();
        }
        _pressed = null;
    }

    private void Tile_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var item = _pressed;
        _pressed = null;
        _dragged = true;
        var data = new DataObject();
        data.SetFileDropList(new System.Collections.Specialized.StringCollection { item.Path });
        _dragging = true;
        try { DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        catch (Exception ex) { Debug.WriteLine("[Stack] drag out failed: " + ex.Message); }
        finally { _dragging = false; }
        Reload(); // a moved file is gone from the folder
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ShelfItem item)
        {
            try { Process.Start("explorer.exe", $"/select,\"{item.Path}\""); } catch { }
            Hide();
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start("explorer.exe", $"\"{_folder}\""); } catch { }
        Hide();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Hide();
}
