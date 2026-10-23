using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using WinDock.Interop;
using WinDock.Models;

namespace WinDock.Services;

public sealed class RecycleBinService : IRecycleBinService, IDisposable
{
    private readonly object _syncLock = new();
    private readonly System.Threading.Timer? _refreshTimer;
    private RecycleBinStatus _currentStatus = new();
    private bool _isRefreshing;
    private bool _disposed;

    public event EventHandler<RecycleBinStatus>? StatusChanged;

    public RecycleBinService(TimeSpan? refreshInterval = null)
    {
        // Immediate initial query
        RefreshStatus();

        var interval = refreshInterval ?? TimeSpan.FromSeconds(3.5);
        _refreshTimer = new System.Threading.Timer(_ => RefreshStatus(), null, interval, interval);
    }

    public RecycleBinStatus GetStatus()
    {
        lock (_syncLock)
        {
            return _currentStatus;
        }
    }

    public void RefreshStatus()
    {
        if (_disposed) return;

        lock (_syncLock)
        {
            if (_isRefreshing) return;
            _isRefreshing = true;
        }

        try
        {
            var info = new Win32Interop.SHQUERYRBINFO
            {
                cbSize = (uint)Marshal.SizeOf<Win32Interop.SHQUERYRBINFO>()
            };

            int hr = Win32Interop.SHQueryRecycleBin(null, ref info);
            RecycleBinStatus newStatus;

            if (hr == 0) // S_OK
            {
                newStatus = new RecycleBinStatus
                {
                    ItemCount = Math.Max(0, info.i64NumItems),
                    TotalSizeBytes = Math.Max(0, info.i64Size)
                };
            }
            else
            {
                newStatus = new RecycleBinStatus();
            }

            bool changed;
            lock (_syncLock)
            {
                changed = _currentStatus.ItemCount != newStatus.ItemCount
                          || _currentStatus.TotalSizeBytes != newStatus.TotalSizeBytes;
                _currentStatus = newStatus;
            }

            if (changed)
            {
                StatusChanged?.Invoke(this, newStatus);
            }
        }
        catch
        {
            // Resilient to COM/Win32 errors
        }
        finally
        {
            lock (_syncLock)
            {
                _isRefreshing = false;
            }
        }
    }

    public void EmptyRecycleBin(bool showConfirmation = false, bool playSound = true)
    {
        uint flags = 0;
        if (!showConfirmation)
        {
            flags |= Win32Interop.SHERB_NOCONFIRMATION;
        }
        if (!playSound)
        {
            flags |= Win32Interop.SHERB_NOSOUND;
        }
        flags |= Win32Interop.SHERB_NOPROGRESSUI;

        EmptyRecycleBin(flags);
    }

    public void EmptyRecycleBin(uint flags)
    {
        try
        {
            Win32Interop.SHEmptyRecycleBin(IntPtr.Zero, null, flags);
        }
        catch
        {
            // Ignore failure
        }

        RefreshStatus();
    }

    public void OpenRecycleBin()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleFolder")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch failure
        }
    }

    public void OpenDownloads()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("explorer.exe", "shell:Downloads")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch failure
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _refreshTimer?.Dispose();
    }
}
