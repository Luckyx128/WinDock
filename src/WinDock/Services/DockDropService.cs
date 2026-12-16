using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace WinDock.Services;

/// <summary>What dropping files on a dock icon does.</summary>
public enum DockDropAction
{
    None,
    /// <summary>Opens the files with the app (Chrome, an editor...).</summary>
    OpenWith,
    /// <summary>Moves the files into the folder (Ctrl copies).</summary>
    IntoFolder,
}

/// <summary>
/// Files dropped on dock icons: an app opens them, a folder receives them (move; Ctrl copies). Kept free of WPF
/// event types so it can be exercised from code (snapshot self-test) without a real drag.
/// </summary>
public static class DockDropService
{
    /// <summary>Decides what a drop on a dock item whose target is <paramref name="targetPath"/> (exe or folder) does.</summary>
    public static DockDropAction Classify(string? targetPath)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return DockDropAction.None;
        if (Directory.Exists(targetPath)) return DockDropAction.IntoFolder;
        if (!File.Exists(targetPath) || !targetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return DockDropAction.None;

        string exe = Path.GetFileName(targetPath);
        // Explorer, the Store app host and packaged apps don't take files as command-line arguments.
        if (exe.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ||
            exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) ||
            targetPath.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0)
            return DockDropAction.None;
        return DockDropAction.OpenWith;
    }

    /// <summary>Runs the drop. Returns false when nothing was done.</summary>
    public static bool Execute(string? targetPath, string[] files, bool copy)
    {
        files = files.Where(f => File.Exists(f) || Directory.Exists(f)).ToArray();
        if (files.Length == 0) return false;

        switch (Classify(targetPath))
        {
            case DockDropAction.OpenWith:
                Process.Start(new ProcessStartInfo(targetPath!, string.Join(" ", files.Select(f => "\"" + f + "\"")))
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(files[0]) ?? string.Empty,
                });
                return true;

            case DockDropAction.IntoFolder:
                bool any = false;
                foreach (var src in files)
                {
                    string dest = Path.Combine(targetPath!, Path.GetFileName(src.TrimEnd('\\')));
                    if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase)) continue;
                    // Shell copy/move: Windows' own progress and "replace or skip?" dialogs, and undo-friendly.
                    try
                    {
                        if (Directory.Exists(src))
                        {
                            if (copy) FileSystem.CopyDirectory(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                            else FileSystem.MoveDirectory(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                        }
                        else
                        {
                            if (copy) FileSystem.CopyFile(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                            else FileSystem.MoveFile(src, dest, UIOption.AllDialogs, UICancelOption.DoNothing);
                        }
                        any = true;
                    }
                    catch (Exception ex) { Debug.WriteLine("[DockDrop] " + ex.Message); }
                }
                return any;
        }
        return false;
    }

    /// <summary>The user's Downloads folder (it can be moved, so it is asked from Windows).</summary>
    public static string? DownloadsFolder
    {
        get
        {
            try
            {
                var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
                if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) == 0)
                {
                    string path = Marshal.PtrToStringUni(p)!;
                    Marshal.FreeCoTaskMem(p);
                    return path;
                }
            }
            catch { }
            return null;
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint flags, IntPtr token, out IntPtr path);
}
