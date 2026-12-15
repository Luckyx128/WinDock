using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinDock.Interop;
using WinDock.Models;

namespace WinDock.Services;

public sealed class WindowTrackerService : IWindowTrackerService
{
    private sealed class CachedWindowMetadata
    {
        public required string ProcessName { get; init; }
        public string ExecutablePath { get; init; } = string.Empty;
        public ImageSource? Icon { get; init; }
    }

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    private static readonly HashSet<string> ExcludedClassNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        Win32Interop.ShellTrayWndClassName,
        Win32Interop.ShellSecondaryTrayWndClassName,
        "Windows.UI.Core.CoreWindow",
        "Shell_LightDismissOverlay"
    };

    private readonly Dictionary<IntPtr, CachedWindowMetadata> _metadataCache = new();
    private readonly uint _currentProcessId = (uint)Environment.ProcessId;

    public IReadOnlyList<AppWindowInfo> GetOpenWindows(IntPtr excludeWindowHandle)
    {
        var results = new List<AppWindowInfo>();
        var activeHandles = new HashSet<IntPtr>();
        IntPtr foregroundHwnd = Win32Interop.GetForegroundWindow();

        Win32Interop.EnumWindows((hWnd, _) =>
        {
            if (hWnd == IntPtr.Zero || hWnd == excludeWindowHandle)
            {
                return true;
            }

            if (!Win32Interop.IsWindowVisible(hWnd))
            {
                return true;
            }

            int exStyle = Win32Interop.GetWindowLong(hWnd, Win32Interop.GWL_EXSTYLE);
            if ((exStyle & Win32Interop.WS_EX_TOOLWINDOW) != 0)
            {
                return true;
            }

            IntPtr owner = Win32Interop.GetWindow(hWnd, Win32Interop.GW_OWNER);
            if (owner != IntPtr.Zero && (exStyle & Win32Interop.WS_EX_APPWINDOW) == 0)
            {
                return true;
            }

            if (IsWindowCloaked(hWnd))
            {
                return true;
            }

            if (!Win32Interop.IsIconic(hWnd))
            {
                if (Win32Interop.GetWindowRect(hWnd, out Win32Interop.RECT r))
                {
                    if ((r.right - r.left) <= 0 || (r.bottom - r.top) <= 0)
                    {
                        return true;
                    }
                }
            }

            string title = GetWindowTitle(hWnd);
            if (string.IsNullOrWhiteSpace(title))
            {
                return true;
            }

            string className = GetWindowClassName(hWnd);
            if (ExcludedClassNames.Contains(className))
            {
                return true;
            }

            Win32Interop.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0 || pid == _currentProcessId)
            {
                return true;
            }

            activeHandles.Add(hWnd);
            var metadata = GetOrExtractMetadata(hWnd, pid, title);

            results.Add(new AppWindowInfo
            {
                Handle = hWnd,
                Title = title,
                ProcessName = metadata.ProcessName,
                ExecutablePath = metadata.ExecutablePath,
                Icon = metadata.Icon,
                IsFocused = hWnd == foregroundHwnd,
                IsMinimized = Win32Interop.IsIconic(hWnd)
            });

            return true;
        }, IntPtr.Zero);

        PruneCache(activeHandles);
        return results;
    }

    public void ToggleOrActivateWindow(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !Win32Interop.IsWindow(handle))
        {
            return;
        }

        IntPtr foregroundHwnd = Win32Interop.GetForegroundWindow();
        if (foregroundHwnd == handle && !Win32Interop.IsIconic(handle))
        {
            MinimizeWindow(handle);
        }
        else
        {
            ActivateWindow(handle);
        }
    }

    public void MinimizeWindow(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !Win32Interop.IsWindow(handle))
        {
            return;
        }

        try
        {
            Win32Interop.ShowWindow(handle, Win32Interop.SW_MINIMIZE);
            Win32Interop.ShowWindowAsync(handle, Win32Interop.SW_MINIMIZE);
        }
        catch
        {
            // Ignore minimize errors
        }
    }

    public void ActivateWindow(IntPtr handle)
    {
        if (handle == IntPtr.Zero || !Win32Interop.IsWindow(handle))
        {
            return;
        }

        // 1) Se IsIconic(handle), ShowWindow(handle, SW_RESTORE); senão ShowWindow(handle, SW_SHOW).
        if (Win32Interop.IsIconic(handle))
        {
            Win32Interop.ShowWindow(handle, Win32Interop.SW_RESTORE);
        }
        else
        {
            Win32Interop.ShowWindow(handle, Win32Interop.SW_SHOW);
        }

        // 2) Obtenha foregroundHwnd. Se foregroundHwnd == handle, retorne.
        IntPtr foregroundHwnd = Win32Interop.GetForegroundWindow();
        if (foregroundHwnd == handle)
        {
            return;
        }

        // 3) Obtenha currentThreadId, foregroundThreadId e targetThreadId.
        uint currentThreadId = Win32Interop.GetCurrentThreadId();
        uint foregroundThreadId = Win32Interop.GetWindowThreadProcessId(foregroundHwnd, out _);
        uint targetThreadId = Win32Interop.GetWindowThreadProcessId(handle, out uint targetPid);

        // 4) Chame AllowSetForegroundWindow.
        try
        {
            Win32Interop.AllowSetForegroundWindow((int)targetPid);
            Win32Interop.AllowSetForegroundWindow(Win32Interop.ASFW_ANY);
            Win32Interop.LockSetForegroundWindow(Win32Interop.LSFW_UNLOCK);
        }
        catch { }

        // 5) Faça AttachThreadInput(currentThreadId, foregroundThreadId, true) e AttachThreadInput(currentThreadId, targetThreadId, true).
        bool attachedForeground = false;
        bool attachedTarget = false;

        if (foregroundThreadId != 0 && foregroundThreadId != currentThreadId)
        {
            attachedForeground = Win32Interop.AttachThreadInput(currentThreadId, foregroundThreadId, true);
        }
        if (targetThreadId != 0 && targetThreadId != currentThreadId)
        {
            attachedTarget = Win32Interop.AttachThreadInput(currentThreadId, targetThreadId, true);
        }

        try
        {
            // 6) Fure a pilha do DWM:
            Win32Interop.SetWindowPos(
                handle,
                Win32Interop.HWND_TOPMOST,
                0, 0, 0, 0,
                Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE | Win32Interop.SWP_SHOWWINDOW);

            bool ok = Win32Interop.SetForegroundWindow(handle);

            Win32Interop.SetWindowPos(
                handle,
                Win32Interop.HWND_NOTOPMOST,
                0, 0, 0, 0,
                Win32Interop.SWP_NOMOVE | Win32Interop.SWP_NOSIZE);

            Win32Interop.BringWindowToTop(handle);

            if (!ok)
            {
                Win32Interop.SwitchToThisWindow(handle, true);
            }
        }
        catch
        {
            try
            {
                Win32Interop.SwitchToThisWindow(handle, true);
            }
            catch { }
        }
        finally
        {
            // 7) No bloco finally: desanexe os threads em ordem inversa.
            if (attachedTarget)
            {
                try { Win32Interop.AttachThreadInput(currentThreadId, targetThreadId, false); } catch { }
            }
            if (attachedForeground)
            {
                try { Win32Interop.AttachThreadInput(currentThreadId, foregroundThreadId, false); } catch { }
            }
        }

        // 8) Fallback: se GetForegroundWindow() != handle, simule VK_MENU (Alt) down e up, e chame SetForegroundWindow e SwitchToThisWindow.
        if (Win32Interop.GetForegroundWindow() != handle)
        {
            try
            {
                Win32Interop.keybd_event(Win32Interop.VK_MENU, 0, 0, UIntPtr.Zero);
                Win32Interop.keybd_event(Win32Interop.VK_MENU, 0, Win32Interop.KEYEVENTF_KEYUP, UIntPtr.Zero);
                Win32Interop.SetForegroundWindow(handle);
                Win32Interop.SwitchToThisWindow(handle, true);
            }
            catch { }
        }
    }

    public bool IsForegroundWindowFullscreen()
    {
        return IsForegroundWindowFullscreen(IntPtr.Zero);
    }

    public bool IsForegroundWindowFullscreen(IntPtr excludeWindowHandle)
    {
        IntPtr fg = Win32Interop.GetForegroundWindow();
        if (fg == IntPtr.Zero || !Win32Interop.IsWindow(fg))
        {
            return false;
        }

        if (excludeWindowHandle != IntPtr.Zero && fg == excludeWindowHandle)
        {
            return false;
        }

        Win32Interop.GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid == _currentProcessId)
        {
            return false;
        }

        IntPtr shell = Win32Interop.GetShellWindow();
        IntPtr desktop = Win32Interop.GetDesktopWindow();
        if (fg == shell || fg == desktop)
        {
            return false;
        }

        string className = GetWindowClassName(fg);
        if (ExcludedClassNames.Contains(className))
        {
            return false;
        }

        if (IsWindowCloaked(fg) || Win32Interop.IsIconic(fg) || !Win32Interop.IsWindowVisible(fg))
        {
            return false;
        }

        int style = Win32Interop.GetWindowLong(fg, Win32Interop.GWL_STYLE);
        bool isMaximized = Win32Interop.IsZoomed(fg) || ((style & Win32Interop.WS_MAXIMIZE) != 0);
        bool hasCaption = (style & Win32Interop.WS_CAPTION) == Win32Interop.WS_CAPTION;

        if (isMaximized || hasCaption)
        {
            return false;
        }

        if (Win32Interop.GetWindowRect(fg, out var rect))
        {
            int screenWidth = Win32Interop.GetSystemMetrics(Win32Interop.SM_CXSCREEN);
            int screenHeight = Win32Interop.GetSystemMetrics(Win32Interop.SM_CYSCREEN);

            if (rect.left == 0 &&
                rect.top == 0 &&
                rect.right == screenWidth &&
                rect.bottom == screenHeight)
            {
                return true;
            }
        }

        return false;
    }

    public ImageSource? ExtractIconForPath(string filePath)
    {
        return ExtractIcon(filePath);
    }

    public static ImageSource? ExtractIcon(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        if (PackagedAppInterop.IsAppsFolderPath(filePath))
        {
            return PackagedAppInterop.LoadAppsFolderIcon(filePath);
        }

        // Packaged desktop apps (Xbox, Dia...): the unplated package logo instead of the .exe icon.
        var packageLogo = PackagedAppInterop.LoadPackageLogoForExecutable(filePath);
        if (packageLogo != null)
        {
            return packageLogo;
        }

        try
        {
            ParsePathAndArguments(filePath, out string cleanPath, out string arguments);
            if (string.IsNullOrWhiteSpace(cleanPath))
            {
                return null;
            }

            // 1. If path is a .lnk shortcut: resolve destination and icon via COM IShellLink / SHGetFileInfo
            if (cleanPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                if (Win32Interop.TryResolveShortcut(cleanPath, out string target, out string lnkArgs, out string iconLoc))
                {
                    // Check if shortcut points to a PWA (e.g. YouTube with --app-id=...)
                    if (!string.IsNullOrWhiteSpace(lnkArgs) && lnkArgs.Contains("--app-id=", StringComparison.OrdinalIgnoreCase))
                    {
                        var pwaIcon = TryFindPwaIcon(Path.GetFileNameWithoutExtension(cleanPath), lnkArgs);
                        if (pwaIcon != null) return pwaIcon;
                    }

                    if (!string.IsNullOrWhiteSpace(iconLoc) && File.Exists(iconLoc))
                    {
                        var icon = LoadIconOrPng(iconLoc);
                        if (icon != null) return icon;
                    }

                    var shellLnkIcon = Win32Interop.ExtractShellIcon(cleanPath, true);
                    if (shellLnkIcon != null) return shellLnkIcon;

                    cleanPath = target;
                    arguments = lnkArgs;
                }
                else
                {
                    var shellLnkIcon = Win32Interop.ExtractShellIcon(cleanPath, true);
                    if (shellLnkIcon != null) return shellLnkIcon;
                }
            }

            // 2. If arguments contain --app-id= (Chrome / Edge PWAs)
            if (!string.IsNullOrWhiteSpace(arguments) && arguments.Contains("--app-id=", StringComparison.OrdinalIgnoreCase))
            {
                var pwaIcon = TryFindPwaIcon(null, arguments);
                if (pwaIcon != null) return pwaIcon;
            }

            // 3. Fallback path expansion and system directories check
            if (!File.Exists(cleanPath))
            {
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string sys32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
                if (File.Exists(Path.Combine(sys32, cleanPath)))
                {
                    cleanPath = Path.Combine(sys32, cleanPath);
                }
                else if (File.Exists(Path.Combine(winDir, cleanPath)))
                {
                    cleanPath = Path.Combine(winDir, cleanPath);
                }
            }

            if (File.Exists(cleanPath))
            {
                // Prefer native Shell extraction for full fidelity
                var shellIcon = Win32Interop.ExtractShellIcon(cleanPath, true);
                if (shellIcon != null) return shellIcon;

                using var associatedIcon = System.Drawing.Icon.ExtractAssociatedIcon(cleanPath);
                if (associatedIcon != null)
                {
                    var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                        associatedIcon.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    bitmap.Freeze();
                    return bitmap;
                }
            }
        }
        catch
        {
            // Ignore extraction errors
        }

        return null;
    }

    public static void ParsePathAndArguments(string rawPath, out string cleanPath, out string arguments)
    {
        cleanPath = string.Empty;
        arguments = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath)) return;

        string trimmed = rawPath.Trim();
        if (trimmed.StartsWith("\""))
        {
            int endQuote = trimmed.IndexOf('\"', 1);
            if (endQuote > 1)
            {
                cleanPath = trimmed.Substring(1, endQuote - 1).Trim();
                arguments = trimmed.Substring(endQuote + 1).Trim();
            }
            else
            {
                cleanPath = trimmed.Trim('\"');
            }
        }
        else
        {
            cleanPath = trimmed;
            if (!File.Exists(cleanPath))
            {
                int exeIdx = cleanPath.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exeIdx > 0 && cleanPath.Length > exeIdx + 4 && char.IsWhiteSpace(cleanPath[exeIdx + 4]))
                {
                    string candidate = cleanPath.Substring(0, exeIdx + 4).Trim();
                    arguments = cleanPath.Substring(exeIdx + 4).Trim();
                    cleanPath = candidate;
                }
            }
        }

        cleanPath = Environment.ExpandEnvironmentVariables(cleanPath);
    }

    public static ImageSource? TryFindPwaIcon(string? appIdOrTitle, string? arguments = null)
    {
        try
        {
            string? appId = null;
            if (!string.IsNullOrWhiteSpace(arguments))
            {
                int idIdx = arguments.IndexOf("--app-id=", StringComparison.OrdinalIgnoreCase);
                if (idIdx >= 0)
                {
                    string sub = arguments.Substring(idIdx + 9).Trim('\"', ' ');
                    int spaceIdx = sub.IndexOf(' ');
                    appId = spaceIdx > 0 ? sub.Substring(0, spaceIdx) : sub;
                }
            }

            if (string.IsNullOrWhiteSpace(appId) && !string.IsNullOrWhiteSpace(appIdOrTitle) && appIdOrTitle.Length >= 20 && !appIdOrTitle.Contains(" "))
            {
                appId = appIdOrTitle;
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var chromeUserDataDirs = new List<string>
            {
                Path.Combine(localAppData, @"Google\Chrome\User Data\Default\Web Applications"),
                Path.Combine(localAppData, @"Microsoft\Edge\User Data\Default\Web Applications")
            };

            string chromeUserBase = Path.Combine(localAppData, @"Google\Chrome\User Data");
            if (Directory.Exists(chromeUserBase))
            {
                try
                {
                    foreach (var dir in Directory.GetDirectories(chromeUserBase, "Profile *"))
                    {
                        chromeUserDataDirs.Add(Path.Combine(dir, "Web Applications"));
                    }
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(appId))
            {
                foreach (var webAppDir in chromeUserDataDirs)
                {
                    if (!Directory.Exists(webAppDir)) continue;

                    string crxDir = Path.Combine(webAppDir, $"_crx_{appId}");
                    if (Directory.Exists(crxDir))
                    {
                        var icoFiles = Directory.GetFiles(crxDir, "*.ico");
                        if (icoFiles.Length > 0)
                        {
                            var img = LoadIconOrPng(icoFiles[0]);
                            if (img != null) return img;
                        }
                    }

                    string manifestDir = Path.Combine(webAppDir, "Manifest Resources", appId, "Icons");
                    if (Directory.Exists(manifestDir))
                    {
                        var pngs = Directory.GetFiles(manifestDir, "*.png");
                        string? best = null;
                        int bestRes = 0;
                        foreach (var png in pngs)
                        {
                            string fn = Path.GetFileNameWithoutExtension(png);
                            if (int.TryParse(fn, out int res) && res > bestRes)
                            {
                                bestRes = res;
                                best = png;
                            }
                        }
                        if (best != null)
                        {
                            var img = LoadIconOrPng(best);
                            if (img != null) return img;
                        }
                    }
                }
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string startPrograms = Path.Combine(appData, @"Microsoft\Windows\Start Menu\Programs");
            var startMenuAppDirs = new List<string>
            {
                Path.Combine(startPrograms, "apps do Chrome"),
                Path.Combine(startPrograms, "Chrome Apps"),
                Path.Combine(startPrograms, "Aplicativos do Chrome"),
                Path.Combine(startPrograms, "Edge Apps"),
                Path.Combine(startPrograms, "Aplicativos do Edge")
            };

            foreach (var sDir in startMenuAppDirs)
            {
                if (!Directory.Exists(sDir)) continue;

                var lnks = Directory.GetFiles(sDir, "*.lnk");
                foreach (var lnk in lnks)
                {
                    string name = Path.GetFileNameWithoutExtension(lnk);
                    bool match = false;
                    if (!string.IsNullOrWhiteSpace(appIdOrTitle) &&
                        (name.IndexOf(appIdOrTitle, StringComparison.OrdinalIgnoreCase) >= 0 ||
                         appIdOrTitle.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        match = true;
                    }
                    else if (!string.IsNullOrWhiteSpace(appId))
                    {
                        if (Win32Interop.TryResolveShortcut(lnk, out _, out string lnkArgs, out _))
                        {
                            if (lnkArgs.IndexOf(appId, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                match = true;
                            }
                        }
                    }

                    if (match)
                    {
                        var icon = Win32Interop.ExtractShellIcon(lnk, true);
                        if (icon != null) return icon;
                    }
                }
            }

            // Window titles may contain wildcard or path characters ('*', '?', '|', ':'), which are invalid search patterns.
            if (!string.IsNullOrWhiteSpace(appIdOrTitle) &&
                appIdOrTitle.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                appIdOrTitle.IndexOfAny(new[] { '*', '?' }) < 0)
            {
                foreach (var webAppDir in chromeUserDataDirs)
                {
                    if (!Directory.Exists(webAppDir)) continue;
                    try
                    {
                        var matchedIcos = Directory.GetFiles(webAppDir, $"*{appIdOrTitle}*.ico", SearchOption.AllDirectories);
                        if (matchedIcos.Length > 0)
                        {
                            var img = LoadIconOrPng(matchedIcos[0]);
                            if (img != null) return img;
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        return null;
    }

    public static ImageSource? LoadIconOrPng(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return null;

            if (filePath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
            {
                using var icon = new System.Drawing.Icon(filePath, new System.Drawing.Size(48, 48));
                var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            else
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(filePath, UriKind.Absolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }
        catch
        {
            return null;
        }
    }

    private static bool IsWindowCloaked(IntPtr hWnd)
    {
        int hr = Win32Interop.DwmGetWindowAttribute(
            hWnd,
            Win32Interop.DWMWA_CLOAKED,
            out int cloaked,
            sizeof(int));

        return hr == 0 && cloaked != 0;
    }

    private static string GetWindowTitle(IntPtr hWnd)
    {
        int length = Win32Interop.GetWindowTextLength(hWnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(length + 1);
        int read = Win32Interop.GetWindowText(hWnd, sb, sb.Capacity);
        return read > 0 ? sb.ToString() : string.Empty;
    }

    private static string GetWindowClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        int read = Win32Interop.GetClassName(hWnd, sb, sb.Capacity);
        return read > 0 ? sb.ToString() : string.Empty;
    }

    private CachedWindowMetadata GetOrExtractMetadata(IntPtr hWnd, uint pid, string windowTitle)
    {
        if (_metadataCache.TryGetValue(hWnd, out var cached) && cached.Icon != null)
        {
            return cached;
        }

        string? exePath = TryGetExecutablePath(pid, out string processName);

        // Store/UWP apps (Settings, Calculator...) are hosted by ApplicationFrameHost.exe: identify the real app by
        // its AppUserModelID, so it gets its own logo, its own dock item and can be relaunched/pinned
        // ("shell:AppsFolder\<AUMID>"). Until the AUMID is known the window is not cached, so it is retried.
        if (string.Equals(processName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            string? aumid = PackagedAppInterop.GetHostedAppUserModelId(hWnd);
            ImageSource? packagedIcon = !string.IsNullOrWhiteSpace(aumid) ? PackagedAppInterop.LoadAppsFolderIcon(aumid) : null;
            if (packagedIcon != null)
            {
                var packaged = new CachedWindowMetadata
                {
                    ProcessName = aumid!,
                    ExecutablePath = PackagedAppInterop.AppsFolderPrefix + aumid,
                    Icon = packagedIcon
                };
                _metadataCache[hWnd] = packaged;
                return packaged;
            }

            return new CachedWindowMetadata
            {
                ProcessName = processName,
                ExecutablePath = exePath ?? string.Empty,
                Icon = TryExtractWindowIcon(hWnd, exePath, windowTitle)
            };
        }

        ImageSource? icon = TryExtractWindowIcon(hWnd, exePath, windowTitle);

        var metadata = new CachedWindowMetadata
        {
            ProcessName = processName,
            ExecutablePath = exePath ?? string.Empty,
            Icon = icon
        };

        if (icon != null)
        {
            _metadataCache[hWnd] = metadata;
        }

        return metadata;
    }

    private static string? TryGetExecutablePath(uint pid, out string processName)
    {
        processName = "App";
        string? exePath = null;

        IntPtr hProcess = Win32Interop.OpenProcess(Win32Interop.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (Win32Interop.QueryFullProcessImageName(hProcess, 0, sb, ref size) && size > 0)
                {
                    exePath = sb.ToString();
                    string fileName = Path.GetFileNameWithoutExtension(exePath);
                    if (!string.IsNullOrWhiteSpace(fileName))
                    {
                        processName = fileName;
                    }
                }
            }
            finally
            {
                Win32Interop.CloseHandle(hProcess);
            }
        }

        if (exePath == null || processName == "App")
        {
            try
            {
                using var process = Process.GetProcessById((int)pid);
                if (!string.IsNullOrWhiteSpace(process.ProcessName))
                {
                    processName = process.ProcessName;
                }

                exePath ??= process.MainModule?.FileName;
            }
            catch
            {
                // Ignore access denied for protected system processes
            }
        }

        return exePath;
    }

    private static bool IsLikelyPwaWindowTitle(string? windowTitle)
    {
        if (string.IsNullOrWhiteSpace(windowTitle))
        {
            return false;
        }

        string t = windowTitle.TrimEnd();
        return !(t.EndsWith("Google Chrome", StringComparison.OrdinalIgnoreCase) ||
                 t.EndsWith("Microsoft Edge", StringComparison.OrdinalIgnoreCase) ||
                 t.EndsWith("Microsoft\u200b Edge", StringComparison.OrdinalIgnoreCase));
    }

    private ImageSource? TryExtractWindowIcon(IntPtr hWnd, string? exePath, string windowTitle)
    {
        // 1. Installed PWAs (e.g. YouTube) run inside chrome.exe / msedge.exe with the app name as window title.
        //    Regular browser windows end with " - Google Chrome" / " - Microsoft Edge" and keep the browser icon.
        string procName = !string.IsNullOrWhiteSpace(exePath) ? Path.GetFileNameWithoutExtension(exePath) : string.Empty;
        bool isBrowser = string.Equals(procName, "chrome", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(procName, "msedge", StringComparison.OrdinalIgnoreCase);

        if (isBrowser && IsLikelyPwaWindowTitle(windowTitle))
        {
            var pwaIcon = TryFindPwaIcon(windowTitle);
            if (pwaIcon != null) return pwaIcon;
        }

        // 2. Packaged desktop apps: same unplated package logo as their pinned item, not the window's HICON.
        if (exePath != null)
        {
            var packageLogo = PackagedAppInterop.LoadPackageLogoForExecutable(exePath);
            if (packageLogo != null) return packageLogo;
        }

        try
        {
            IntPtr hIcon = QueryWindowHIcon(hWnd);
            if (hIcon != IntPtr.Zero)
            {
                var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                    hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
        }
        catch
        {
            // Fall through to executable icon extraction
        }

        if (!string.IsNullOrWhiteSpace(exePath))
        {
            return ExtractIcon(exePath);
        }

        return null;
    }

    private static IntPtr QueryWindowHIcon(IntPtr hWnd)
    {
        IntPtr hIcon = IntPtr.Zero;

        Win32Interop.SendMessageTimeout(
            hWnd,
            Win32Interop.WM_GETICON,
            new IntPtr(Win32Interop.ICON_BIG),
            IntPtr.Zero,
            Win32Interop.SMTO_ABORTIFHUNG,
            50,
            out hIcon);

        if (hIcon == IntPtr.Zero)
        {
            Win32Interop.SendMessageTimeout(
                hWnd,
                Win32Interop.WM_GETICON,
                new IntPtr(Win32Interop.ICON_SMALL2),
                IntPtr.Zero,
                Win32Interop.SMTO_ABORTIFHUNG,
                50,
                out hIcon);
        }

        if (hIcon == IntPtr.Zero)
        {
            Win32Interop.SendMessageTimeout(
                hWnd,
                Win32Interop.WM_GETICON,
                new IntPtr(Win32Interop.ICON_SMALL),
                IntPtr.Zero,
                Win32Interop.SMTO_ABORTIFHUNG,
                50,
                out hIcon);
        }

        if (hIcon == IntPtr.Zero)
        {
            hIcon = Win32Interop.GetClassLongPtr(hWnd, Win32Interop.GCL_HICON);
        }

        if (hIcon == IntPtr.Zero)
        {
            hIcon = Win32Interop.GetClassLongPtr(hWnd, Win32Interop.GCL_HICONSM);
        }

        return hIcon;
    }

    private void PruneCache(HashSet<IntPtr> activeHandles)
    {
        if (_metadataCache.Count <= activeHandles.Count)
        {
            return;
        }

        var staleKeys = new List<IntPtr>();
        foreach (IntPtr key in _metadataCache.Keys)
        {
            if (!activeHandles.Contains(key))
            {
                staleKeys.Add(key);
            }
        }

        foreach (IntPtr key in staleKeys)
        {
            _metadataCache.Remove(key);
        }
    }
}
