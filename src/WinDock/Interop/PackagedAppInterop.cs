using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinDock.Interop;

/// <summary>
/// Microsoft Store / UWP apps (Settings, Calculator...) run inside ApplicationFrameHost.exe, so the window and
/// process icons belong to the host. These helpers identify the real app by its AppUserModelID and load the
/// package logo through the shell ("shell:AppsFolder\&lt;AUMID&gt;"), the same source the Windows taskbar uses.
/// </summary>
public static class PackagedAppInterop
{
    public const string AppsFolderPrefix = @"shell:AppsFolder\";
    private const string CoreWindowClass = "Windows.UI.Core.CoreWindow";

    public static bool IsAppsFolderPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// AppUserModelID of a window hosted by ApplicationFrameHost: first the frame's own property store,
    /// then the process of its CoreWindow child (only attached while the app is not suspended).
    /// </summary>
    public static string? GetHostedAppUserModelId(IntPtr frameHwnd)
    {
        string? aumid = GetWindowAppUserModelId(frameHwnd);
        if (!string.IsNullOrWhiteSpace(aumid)) return aumid;

        IntPtr core = FindWindowEx(frameHwnd, IntPtr.Zero, CoreWindowClass, null);
        if (core == IntPtr.Zero) return null;

        aumid = GetWindowAppUserModelId(core);
        if (!string.IsNullOrWhiteSpace(aumid)) return aumid;

        Win32Interop.GetWindowThreadProcessId(core, out uint pid);
        return pid != 0 ? GetProcessAppUserModelId(pid) : null;
    }

    public static string? GetWindowAppUserModelId(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;

        IPropertyStore? store = null;
        var pv = new PROPVARIANT();
        try
        {
            Guid iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(hwnd, ref iid, out store) != 0 || store == null) return null;

            var key = PKEY_AppUserModel_ID;
            if (store.GetValue(ref key, out pv) != 0) return null;
            return pv.vt == VT_LPWSTR && pv.pointerValue != IntPtr.Zero ? Marshal.PtrToStringUni(pv.pointerValue) : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            PropVariantClear(ref pv);
            if (store != null) Marshal.ReleaseComObject(store);
        }
    }

    public static string? GetProcessAppUserModelId(uint pid)
    {
        IntPtr hProcess = Win32Interop.OpenProcess(Win32Interop.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess == IntPtr.Zero) return null;
        try
        {
            uint length = 512;
            var sb = new StringBuilder((int)length);
            return GetApplicationUserModelId(hProcess, ref length, sb) == 0 ? sb.ToString() : null;
        }
        finally
        {
            Win32Interop.CloseHandle(hProcess);
        }
    }

    /// <summary>
    /// A Store update installs the package in a new versioned folder ("Microsoft.GamingApp_2702.1002.25.0_x64__8wekyb3d8bbwe")
    /// and removes the old one, so a pinned path saved before the update points nowhere: no icon, no launch.
    /// Returns the same executable inside the installed version of that package family, or null when the path still
    /// exists, is not a packaged executable or the package is gone.
    /// </summary>
    public static string? ResolveMovedPackagedExecutable(string? exePath)
    {
        if (!IsPackagedExecutable(exePath) || File.Exists(exePath)) return null;

        const string marker = @"\WindowsApps\";
        int start = exePath!.IndexOf(marker, StringComparison.OrdinalIgnoreCase) + marker.Length;
        int end = exePath.IndexOf('\\', start);
        if (end <= start) return null;

        // Package full name: Name_Version_Arch_ResourceId_PublisherId; family name: Name_PublisherId.
        string folder = exePath.Substring(start, end - start);
        int firstSep = folder.IndexOf('_');
        int lastSep = folder.LastIndexOf('_');
        if (firstSep <= 0 || lastSep <= firstSep || lastSep == folder.Length - 1) return null;
        string family = folder.Substring(0, firstSep) + "_" + folder.Substring(lastSep + 1);
        string relativeExe = exePath.Substring(end + 1);

        try
        {
            foreach (string fullName in GetPackageFullNames(family))
            {
                string? root = GetPackageInstallPath(fullName);
                if (root == null) continue;
                string candidate = Path.Combine(root, relativeExe);
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch
        {
            // Package APIs unavailable: keep the saved path.
        }
        return null;
    }

    private static IEnumerable<string> GetPackageFullNames(string familyName)
    {
        uint count = 0, bufferLength = 0;
        int rc = GetPackagesByPackageFamily(familyName, ref count, null, ref bufferLength, IntPtr.Zero);
        if (rc != ERROR_INSUFFICIENT_BUFFER || count == 0) return Array.Empty<string>();

        var pointers = new IntPtr[count];
        IntPtr buffer = Marshal.AllocHGlobal((int)bufferLength * sizeof(char));
        try
        {
            if (GetPackagesByPackageFamily(familyName, ref count, pointers, ref bufferLength, buffer) != 0) return Array.Empty<string>();
            var names = new List<string>((int)count);
            for (int i = 0; i < count; i++)
            {
                string? name = Marshal.PtrToStringUni(pointers[i]);
                if (!string.IsNullOrEmpty(name)) names.Add(name);
            }
            return names;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static string? GetPackageInstallPath(string fullName)
    {
        uint length = 0;
        if (GetPackagePathByFullName(fullName, ref length, null) != ERROR_INSUFFICIENT_BUFFER) return null;
        var sb = new StringBuilder((int)length);
        return GetPackagePathByFullName(fullName, ref length, sb) == 0 ? sb.ToString() : null;
    }

    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string packageFamilyName, ref uint count,
        [Out] IntPtr[]? packageFullNames, ref uint bufferLength, IntPtr buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagePathByFullName(string packageFullName, ref uint pathLength, StringBuilder? path);

    private static readonly Dictionary<string, ImageSource?> PackageLogoCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True for executables of packaged (Store/MSIX) desktop apps, e.g. "...\WindowsApps\Microsoft.GamingApp_...\XboxPcAppCE.exe".
    /// </summary>
    public static bool IsPackagedExecutable(string? exePath) =>
        !string.IsNullOrWhiteSpace(exePath) &&
        exePath.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0 &&
        exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Logo of a packaged desktop app, read from its AppxManifest: the Square44x44Logo of the &lt;Application&gt;
    /// that runs this executable, in its UNPLATED variant (no accent-colored plate behind it), at 48px or larger.
    /// The .exe icon of these apps is often a plated tile or a low-quality fallback.
    /// </summary>
    public static ImageSource? LoadPackageLogoForExecutable(string exePath)
    {
        if (!IsPackagedExecutable(exePath)) return null;
        if (PackageLogoCache.TryGetValue(exePath, out var cached)) return cached;

        ImageSource? logo = null;
        try
        {
            int idx = exePath.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) + @"\WindowsApps\".Length;
            int end = exePath.IndexOf('\\', idx);
            if (end > idx)
            {
                string packageRoot = exePath.Substring(0, end);
                string relativeExe = exePath.Substring(end + 1);
                string manifestPath = Path.Combine(packageRoot, "AppxManifest.xml");
                if (File.Exists(manifestPath))
                {
                    var doc = XDocument.Load(manifestPath);
                    var apps = doc.Descendants().Where(e => e.Name.LocalName == "Application").ToList();
                    var app = apps.FirstOrDefault(a => string.Equals(((string?)a.Attribute("Executable"))?.Replace('/', '\\'), relativeExe, StringComparison.OrdinalIgnoreCase))
                              ?? apps.FirstOrDefault();
                    string? logoRel = app?.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements")
                                         ?.Attribute("Square44x44Logo")?.Value;
                    if (!string.IsNullOrWhiteSpace(logoRel))
                    {
                        string? file = FindBestLogoFile(Path.Combine(packageRoot, logoRel.Replace('/', '\\')));
                        if (file != null)
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.UriSource = new Uri(file);
                            bmp.EndInit();
                            bmp.Freeze();
                            logo = bmp;
                        }
                    }
                }
            }
        }
        catch
        {
            logo = null;
        }

        PackageLogoCache[exePath] = logo;
        return logo;
    }

    /// <summary>
    /// Picks the resource file for a logo base path ("Assets\Xbox_AppList.png"): unplated target sizes first
    /// (transparent background), then plain target sizes, then scale variants, then the base file.
    /// </summary>
    private static string? FindBestLogoFile(string basePath)
    {
        string dir = Path.GetDirectoryName(basePath) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(basePath);
        string ext = Path.GetExtension(basePath);
        if (!Directory.Exists(dir)) return null;

        string[] candidates =
        {
            "targetsize-48_altform-unplated", "targetsize-64_altform-unplated", "targetsize-96_altform-unplated",
            "targetsize-256_altform-unplated", "targetsize-32_altform-unplated",
            "targetsize-48", "targetsize-64", "targetsize-256",
            "scale-200", "scale-150", "scale-125", "scale-100"
        };
        foreach (string qualifier in candidates)
        {
            string p = Path.Combine(dir, $"{name}.{qualifier}{ext}");
            if (File.Exists(p)) return p;
        }
        return File.Exists(basePath) ? basePath : null;
    }

    /// <summary>
    /// Loads the package logo for "shell:AppsFolder\&lt;AUMID&gt;" (or a bare AUMID) with its transparency.
    /// </summary>
    public static ImageSource? LoadAppsFolderIcon(string aumidOrPath, int size = 48)
    {
        if (string.IsNullOrWhiteSpace(aumidOrPath)) return null;
        string path = IsAppsFolderPath(aumidOrPath) ? aumidOrPath : AppsFolderPrefix + aumidOrPath;

        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory) != 0 || factory == null) return null;
            if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hBitmap) != 0 ||
                hBitmap == IntPtr.Zero)
            {
                return null;
            }
            return BitmapFromHBitmap(hBitmap);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// Copies a 32bpp shell bitmap keeping its (premultiplied) alpha; CreateBitmapSourceFromHBitmap would drop it.
    /// </summary>
    private static BitmapSource? BitmapFromHBitmap(IntPtr hBitmap)
    {
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), out BITMAP bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0) return null;

        int width = bm.bmWidth, height = bm.bmHeight, stride = width * 4;
        var pixels = new byte[stride * height];
        var info = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // top-down
            biPlanes = 1,
            biBitCount = 32
        };

        IntPtr hdc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref info, 0) == 0) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        source.Freeze();
        return source;
    }

    private const ushort VT_LPWSTR = 31;
    private const int SIIGBF_BIGGERSIZEOK = 0x1;
    private const int SIIGBF_ICONONLY = 0x4;
    private static readonly PROPERTYKEY PKEY_AppUserModel_ID = new()
    {
        fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        pid = 5
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr pointerValue;
        public IntPtr padding;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        [PreserveSig] int Commit();
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? propertyStore);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, StringBuilder applicationUserModelId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr h, int c, out BITMAP pv);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
}
