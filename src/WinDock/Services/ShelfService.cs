using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinDock.Interop;

using IDataObject = System.Windows.IDataObject;
using DataFormats = System.Windows.DataFormats;

namespace WinDock.Services;

/// <summary>One thing on the shelf. Always a file on disk: dropped text and images are saved as files first.</summary>
public sealed class ShelfItem
{
    public required string Path { get; init; }
    /// <summary>True when the shelf created the file (text or image) in its own folder.</summary>
    public bool IsOwnedCopy { get; init; }
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\'));

    private ImageSource? _icon;
    /// <summary>Thumbnail for images, the Explorer icon for anything else.</summary>
    public ImageSource? Icon => _icon ??= LoadIcon();

    private ImageSource? LoadIcon()
    {
        string ext = System.IO.Path.GetExtension(Path).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp")
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(Path);
                bmp.DecodePixelWidth = 96;
                bmp.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { }
        }
        return Win32Interop.ExtractShellIcon(Path, true);
    }
}

/// <summary>
/// The shelf: a temporary place for files, text and images dragged from any window, kept until they are dragged
/// out or removed. Files stay where they are (the shelf keeps a reference); text and images are saved as files in
/// %LOCALAPPDATA%\WinDock\Shelf. The list survives restarts (shelf.json).
/// </summary>
public sealed class ShelfService
{
    public static string StoreFolder { get; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinDock", "Shelf");
    private static string ListFile => System.IO.Path.Combine(StoreFolder, "shelf.json");

    public ObservableCollection<ShelfItem> Items { get; } = new();

    /// <param name="persist">False for previews (snapshot mode): starts empty and writes nothing.</param>
    public ShelfService(bool persist = true)
    {
        if (!persist) return;
        Load();
        Items.CollectionChanged += (_, _) => Save();
    }

    /// <summary>True when the data has something the shelf can keep.</summary>
    public static bool CanAccept(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) || data.GetDataPresent(DataFormats.Bitmap) ||
        data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text);

    /// <summary>Adds what was dropped. Returns how many items were added.</summary>
    public int Add(IDataObject data)
    {
        var paths = new List<(string path, bool owned)>();
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files)
            {
                paths.AddRange(files.Where(f => File.Exists(f) || Directory.Exists(f)).Select(f => (f, false)));
            }
            else if (data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource image)
            {
                string file = NewStoreFile("Imagem", ".png");
                using (var fs = File.Create(file))
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(image));
                    enc.Save(fs);
                }
                paths.Add((file, true));
            }
            else if ((data.GetData(DataFormats.UnicodeText) ?? data.GetData(DataFormats.Text)) is string text && text.Trim().Length > 0)
            {
                text = text.Trim();
                bool isUrl = Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https") && !text.Contains('\n');
                if (isUrl)
                {
                    string file = NewStoreFile(SafeName(uri!.Host), ".url");
                    File.WriteAllText(file, "[InternetShortcut]\r\nURL=" + text + "\r\n");
                    paths.Add((file, true));
                }
                else
                {
                    string first = text.Split('\n')[0];
                    string file = NewStoreFile(SafeName(first.Length > 32 ? first[..32] : first), ".txt");
                    File.WriteAllText(file, text);
                    paths.Add((file, true));
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("[Shelf] drop failed: " + ex.Message);
        }

        int added = 0;
        foreach (var (path, owned) in paths)
        {
            if (Items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            Items.Add(new ShelfItem { Path = path, IsOwnedCopy = owned });
            added++;
        }
        return added;
    }

    public void Remove(ShelfItem item)
    {
        Items.Remove(item);
        DeleteIfOwned(item);
    }

    public void Clear()
    {
        foreach (var item in Items.ToList()) DeleteIfOwned(item);
        Items.Clear();
    }

    /// <summary>Drops items whose file is gone (moved out by a drag, deleted elsewhere).</summary>
    public void Prune()
    {
        foreach (var item in Items.Where(i => !File.Exists(i.Path) && !Directory.Exists(i.Path)).ToList()) Items.Remove(item);
    }

    private static void DeleteIfOwned(ShelfItem item)
    {
        if (!item.IsOwnedCopy) return;
        try { if (File.Exists(item.Path)) File.Delete(item.Path); } catch { }
    }

    private static string NewStoreFile(string baseName, string ext)
    {
        Directory.CreateDirectory(StoreFolder);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "Item";
        string path = System.IO.Path.Combine(StoreFolder, baseName + ext);
        for (int n = 2; File.Exists(path); n++) path = System.IO.Path.Combine(StoreFolder, $"{baseName} ({n}){ext}");
        return path;
    }

    private static string SafeName(string s)
    {
        var bad = System.IO.Path.GetInvalidFileNameChars();
        return new string(s.Trim().Select(c => bad.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray()).Trim();
    }

    private sealed record Entry(string Path, bool Owned);

    private void Load()
    {
        try
        {
            if (!File.Exists(ListFile)) return;
            var entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(ListFile)) ?? new();
            foreach (var e in entries.Where(e => File.Exists(e.Path) || Directory.Exists(e.Path)))
                Items.Add(new ShelfItem { Path = e.Path, IsOwnedCopy = e.Owned });
        }
        catch { }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(StoreFolder);
            File.WriteAllText(ListFile, JsonSerializer.Serialize(Items.Select(i => new Entry(i.Path, i.IsOwnedCopy)).ToList()));
        }
        catch { }
    }
}
