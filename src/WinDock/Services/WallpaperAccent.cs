using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;

namespace WinDock.Services;

/// <summary>
/// Accent color taken from the desktop wallpaper: the dominant vivid hue (12 hue buckets weighted by saturation ×
/// brightness over a 64 px thumbnail), then brought into a range that reads well on the dark UI. Returns null for
/// grayscale/very dark wallpapers, so the user's accent stays.
/// </summary>
public static class WallpaperAccent
{
    private const uint SPI_GETDESKWALLPAPER = 0x0073;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, StringBuilder? pv, uint winIni);

    public static string? CurrentWallpaperPath()
    {
        var sb = new StringBuilder(520);
        return SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0) && File.Exists(sb.ToString()) ? sb.ToString() : null;
    }

    /// <summary>
    /// The image the dock's monitor is showing: Wallpaper Engine's active wallpaper when it is running (its Windows
    /// wallpaper sits underneath, unseen), else the Windows wallpaper.
    /// </summary>
    public static string? ActiveWallpaperImage() => WallpaperEngineImage(PrimaryMonitorIndex()) ?? CurrentWallpaperPath();

    private static int PrimaryMonitorIndex()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++) if (screens[i].Primary) return i;
        return 0;
    }

    /// <summary>Wallpaper Engine's config.json (read only), or null when it is not installed/running.</summary>
    public static string? WallpaperEngineConfig()
    {
        try
        {
            if (System.Diagnostics.Process.GetProcessesByName("wallpaper64").Length == 0 &&
                System.Diagnostics.Process.GetProcessesByName("wallpaper32").Length == 0) return null;
            foreach (var lib in SteamLibraries())
            {
                string cfg = Path.Combine(lib, "steamapps", "common", "wallpaper_engine", "config.json");
                if (File.Exists(cfg)) return cfg;
            }
        }
        catch { }
        return null;
    }

    private static System.Collections.Generic.IEnumerable<string> SteamLibraries()
    {
        string? steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrWhiteSpace(steam)) yield break;
        steam = steam.Replace('/', '\\');
        yield return steam;
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
            yield return m.Groups[1].Value.Replace("\\\\", "\\");
    }

    /// <summary>
    /// general.wallpaperconfig.selectedwallpapers["Monitor{n}"].file → that wallpaper's folder → project.json
    /// "preview" (jpg/png/gif; a gif decodes to its first frame).
    /// </summary>
    public static string? WallpaperEngineImage(int monitorIndex)
    {
        try
        {
            string? cfg = WallpaperEngineConfig();
            if (cfg == null) return null;
            using var fs = new FileStream(cfg, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = System.Text.Json.JsonDocument.Parse(fs);
            foreach (var user in doc.RootElement.EnumerateObject())
            {
                if (user.Value.ValueKind != System.Text.Json.JsonValueKind.Object ||
                    !user.Value.TryGetProperty("general", out var general) ||
                    !general.TryGetProperty("wallpaperconfig", out var wc) ||
                    !wc.TryGetProperty("selectedwallpapers", out var selected) ||
                    selected.ValueKind != System.Text.Json.JsonValueKind.Object) continue;

                var mon = PickSelectedWallpaper(selected, monitorIndex);
                if (mon.ValueKind != System.Text.Json.JsonValueKind.Object || !mon.TryGetProperty("file", out var file)) continue;
                string? dir = Path.GetDirectoryName(file.GetString()?.Replace('/', '\\'));
                if (dir == null) continue;
                string project = Path.Combine(dir, "project.json");
                if (!File.Exists(project)) continue;
                using var pdoc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(project));
                if (pdoc.RootElement.TryGetProperty("preview", out var prev) && prev.GetString() is { Length: > 0 } name)
                {
                    string img = Path.Combine(dir, name);
                    if (File.Exists(img)) return img;
                }
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// The "Monitor{n}" keys keep entries of monitors that are gone, and their numbers do not follow the Windows screen
    /// order, so the index alone can name a wallpaper nobody sees. The entry on screen is found, in order, by:
    /// 1. the entry whose file just changed (the user picked a new wallpaper; stale entries never change), remembered in
    ///    %APPDATA%\WinDock\wallpaper-engine-monitor.txt for the next start;
    /// 2. the kind of window Wallpaper Engine draws behind the desktop icons (browser window = web wallpaper), when only
    ///    one entry has that kind (also remembered);
    /// 3. the remembered entry; 4. "Monitor{index}"; 5. the first entry.
    /// </summary>
    private static System.Text.Json.JsonElement PickSelectedWallpaper(System.Text.Json.JsonElement selected, int monitorIndex)
    {
        var entries = new System.Collections.Generic.List<(string Key, System.Text.Json.JsonElement Value)>();
        foreach (var e in selected.EnumerateObject())
            if (e.Value.ValueKind == System.Text.Json.JsonValueKind.Object && e.Value.TryGetProperty("file", out _)) entries.Add((e.Name, e.Value));
        if (entries.Count == 0) return default;
        if (entries.Count == 1) return entries[0].Value;

        var files = new System.Collections.Generic.Dictionary<string, string>();
        foreach (var e in entries) files[e.Key] = e.Value.GetProperty("file").GetString() ?? string.Empty;

        string? changed = null;
        if (_lastSelectedFiles != null)
        {
            foreach (var kv in files)
                if (!_lastSelectedFiles.TryGetValue(kv.Key, out var before) || before != kv.Value) { changed = changed == null ? kv.Key : "\0many"; }
        }
        _lastSelectedFiles = files;
        if (changed != null && changed != "\0many") { Remember(changed); return Entry(changed); }

        if (IsWebWallpaperOnScreen() is bool web)
        {
            var sameKind = entries.FindAll(e => IsWebWallpaperFile(e.Value) == web);
            if (sameKind.Count == 1) { Remember(sameKind[0].Key); return sameKind[0].Value; }
        }

        string? learned = LearnedKey;
        if (learned != null && files.ContainsKey(learned)) return Entry(learned);
        string preferredKey = "Monitor" + monitorIndex;
        return files.ContainsKey(preferredKey) ? Entry(preferredKey) : entries[0].Value;

        System.Text.Json.JsonElement Entry(string key) => entries.Find(e => e.Key == key).Value;
    }

    private static System.Collections.Generic.Dictionary<string, string>? _lastSelectedFiles;
    private static string? _learnedKey;
    private static bool _learnedLoaded;

    private static string LearnedKeyPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDock", "wallpaper-engine-monitor.txt");

    /// <summary>The "Monitor{n}" key last seen as the one on screen (survives restarts).</summary>
    private static string? LearnedKey
    {
        get
        {
            if (!_learnedLoaded)
            {
                _learnedLoaded = true;
                try { if (File.Exists(LearnedKeyPath)) _learnedKey = File.ReadAllText(LearnedKeyPath).Trim(); } catch { }
            }
            return string.IsNullOrEmpty(_learnedKey) ? null : _learnedKey;
        }
    }

    private static void Remember(string key)
    {
        if (LearnedKey == key) return;
        _learnedKey = key;
        if (App.IsSnapshotMode) return; // off-screen rendering never writes the user's files
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LearnedKeyPath)!);
            File.WriteAllText(LearnedKeyPath, key);
        }
        catch { }
    }

    private static bool IsWebWallpaperFile(System.Text.Json.JsonElement entry)
    {
        string f = entry.GetProperty("file").GetString() ?? string.Empty;
        return f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    /// <summary>
    /// True when the visible window of wallpaper64/32 parented to the desktop (WorkerW/Progman) is its embedded browser
    /// (class "WPEDesktopCEFWindow"), false for any other visible desktop window of it, null when none is found.
    /// </summary>
    private static bool? IsWebWallpaperOnScreen()
    {
        var pids = new System.Collections.Generic.HashSet<uint>();
        foreach (string name in new[] { "wallpaper64", "wallpaper32" })
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(name)) { pids.Add((uint)p.Id); p.Dispose(); }
        if (pids.Count == 0) return null;

        bool? result = null;
        var sb = new StringBuilder(256);
        EnumWindows((top, _) =>
        {
            sb.Clear(); GetClassName(top, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls != "WorkerW" && cls != "Progman") return true;
            EnumChildWindows(top, (child, _) =>
            {
                GetWindowThreadProcessId(child, out uint pid);
                if (!pids.Contains(pid) || !IsWindowVisible(child)) return true;
                sb.Clear(); GetClassName(child, sb, sb.Capacity);
                bool web = sb.ToString().Contains("CEF", StringComparison.OrdinalIgnoreCase);
                result = (result ?? false) || web;
                return true;
            }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public static Color? FromImage(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 64;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            var src = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            var px = new byte[w * h * 4];
            src.CopyPixels(px, w * 4, 0);

            var weight = new double[12];
            var sum = new double[12, 3];
            double total = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                double v = max, s = max <= 0 ? 0 : (max - min) / max;
                total += 1;
                if (v < 0.15 || s < 0.25) continue;
                double hue = Hue(r, g, b, max, min);
                int k = (int)(hue / 30) % 12;
                double wgt = s * v * s; // favor saturated colors
                weight[k] += wgt;
                sum[k, 0] += r * wgt; sum[k, 1] += g * wgt; sum[k, 2] += b * wgt;
            }
            int best = 0;
            for (int k = 1; k < 12; k++) if (weight[k] > weight[best]) best = k;
            if (total == 0 || weight[best] / total < 0.01) return null; // grayscale or nearly so

            double R = sum[best, 0] / weight[best], G = sum[best, 1] / weight[best], B = sum[best, 2] / weight[best];
            return Readable(R, G, B);
        }
        catch { return null; }
    }

    private static double Hue(double r, double g, double b, double max, double min)
    {
        double d = max - min;
        if (d <= 0) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    /// <summary>HSL with saturation ≥ 0.55 and lightness in 0.55–0.66: vivid but readable on graphite.</summary>
    private static Color Readable(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = Hue(r, g, b, max, min) / 360, l = (max + min) / 2;
        double s = max == min ? 0 : l > 0.5 ? (max - min) / (2 - max - min) : (max - min) / (max + min);
        s = Math.Max(s, 0.55);
        l = Math.Clamp(l, 0.55, 0.66);
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        static double C(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        return Color.FromRgb((byte)Math.Round(C(p, q, h + 1.0 / 3) * 255), (byte)Math.Round(C(p, q, h) * 255), (byte)Math.Round(C(p, q, h - 1.0 / 3) * 255));
    }
}
