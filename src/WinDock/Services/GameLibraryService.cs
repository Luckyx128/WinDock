using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using WinDock.Interop;
using WinDock.Models;

namespace WinDock.Services;

/// <summary>
/// Installed games from other stores, for the games showcase next to Steam: Xbox app (PC Game Pass / Microsoft Store
/// games, read from the ".GamingRoot" folders and each game's MicrosoftGame.config) and Epic Games (launcher manifests).
/// Read-only; the list is cached and re-read every few minutes.
/// </summary>
public sealed class GameLibraryService
{
    public static readonly string EpicManifestsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");

    /// <summary>Data folder of the per-user Epic launcher (2026+), which replaced the ProgramData manifests.</summary>
    public static readonly string EpicV2DataDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.epicgames.eglv2");

    private static readonly string ArtCacheDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinDock", "GameArt");

    private IReadOnlyList<SteamGameInfo> _cache = Array.Empty<SteamGameInfo>();
    private DateTime _loadedUtc = DateTime.MinValue;
    private readonly object _lock = new();

    /// <summary>Xbox and Epic games, cached for 5 minutes. Safe to call from a background thread.</summary>
    public IReadOnlyList<SteamGameInfo> GetGames()
    {
        lock (_lock)
        {
            if (DateTime.UtcNow - _loadedUtc < TimeSpan.FromMinutes(5)) return _cache;
            var list = new List<SteamGameInfo>();
            try { list.AddRange(LoadXboxGames()); } catch (Exception ex) { Debug.WriteLine("[Games] xbox: " + ex.Message); }
            try { list.AddRange(LoadEpicGames(EpicManifestsDir)); } catch (Exception ex) { Debug.WriteLine("[Games] epic: " + ex.Message); }
            try
            {
                foreach (var g in LoadEpicV2Games(EpicV2DataDir, ArtCacheDir))
                    if (!list.Any(o => o.LaunchUri == g.LaunchUri)) list.Add(g);
            }
            catch (Exception ex) { Debug.WriteLine("[Games] epic v2: " + ex.Message); }
            _cache = list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            _loadedUtc = DateTime.UtcNow;
            return _cache;
        }
    }

    /// <summary>Opens a non-Steam game through its launcher URI or AppsFolder AUMID.</summary>
    public static void Launch(SteamGameInfo game)
    {
        if (string.IsNullOrWhiteSpace(game.LaunchUri)) return;
        try
        {
            if (PackagedAppInterop.IsAppsFolderPath(game.LaunchUri))
                Process.Start(new ProcessStartInfo("explorer.exe", game.LaunchUri) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(game.LaunchUri) { UseShellExecute = true });
        }
        catch (Exception ex) { Debug.WriteLine("[Games] launch failed: " + ex.Message); }
    }

    // ---------------- Xbox ----------------

    /// <summary>Game folders listed in "&lt;drive&gt;:\.GamingRoot" (the Xbox app's install locations).</summary>
    private static IEnumerable<string> XboxRoots()
    {
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            string marker = Path.Combine(drive.RootDirectory.FullName, ".GamingRoot");
            if (!File.Exists(marker)) continue;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(marker); } catch { continue; }
            // Header "RGBX" + 4-byte count, then null-separated UTF-16 folder names relative to the drive root.
            if (bytes.Length <= 8) continue;
            foreach (string rel in Encoding.Unicode.GetString(bytes, 8, bytes.Length - 8).Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                string dir = Path.Combine(drive.RootDirectory.FullName, rel.TrimStart('\\'));
                if (Directory.Exists(dir)) yield return dir;
            }
        }
    }

    private static List<SteamGameInfo> LoadXboxGames()
    {
        var list = new List<SteamGameInfo>();
        var pm = new Windows.Management.Deployment.PackageManager();
        foreach (string root in XboxRoots())
        {
            foreach (string gameDir in Directory.EnumerateDirectories(root))
            {
                string content = Path.Combine(gameDir, "Content");
                string config = Path.Combine(content, "MicrosoftGame.config");
                if (!File.Exists(config)) continue;
                var game = ReadXboxGame(config, content, pm);
                if (game != null) list.Add(game);
            }
        }
        return list;
    }

    private static SteamGameInfo? ReadXboxGame(string configPath, string contentDir, Windows.Management.Deployment.PackageManager pm)
    {
        var doc = XDocument.Load(configPath);
        var root = doc.Root;
        if (root == null) return null;
        var identity = root.Element("Identity");
        string? name = identity?.Attribute("Name")?.Value;
        string? publisher = identity?.Attribute("Publisher")?.Value;
        string? exeId = root.Element("ExecutableList")?.Elements("Executable").Select(e => e.Attribute("Id")?.Value).FirstOrDefault(v => !string.IsNullOrEmpty(v));
        var visuals = root.Element("ShellVisuals");
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(publisher) || string.IsNullOrEmpty(exeId)) return null;

        // The game is registered as a package for this user: its family name gives the AUMID the shell launches.
        var package = pm.FindPackagesForUser(string.Empty, name, publisher).FirstOrDefault();
        if (package == null) return null;

        string displayName = visuals?.Attribute("DefaultDisplayName")?.Value ?? string.Empty;
        if (displayName.Length == 0 || displayName.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase))
        {
            try { displayName = package.DisplayName; } catch { displayName = name; }
        }

        string? Art(string attr) => visuals?.Attribute(attr)?.Value is { Length: > 0 } f && File.Exists(Path.Combine(contentDir, f))
            ? Path.Combine(contentDir, f) : null;
        string? squareArt = Art("Square480x480Logo") ?? Art("Square150x150Logo") ?? Art("StoreLogo");
        string? iconArt = Art("Square44x44Logo") ?? squareArt;

        return new SteamGameInfo
        {
            AppId = StableId("xbox:" + name),
            Name = displayName,
            Source = "Xbox",
            LaunchUri = PackagedAppInterop.AppsFolderPrefix + package.Id.FamilyName + "!" + exeId,
            PosterArt = LoadBitmap(squareArt, 236),
            IconImage = LoadBitmap(iconArt, 64),
            IconPath = iconArt,
        };
    }

    // ---------------- Epic ----------------

    /// <summary>Games from the Epic launcher's "*.item" manifests (apps such as the Unreal Engine are skipped).</summary>
    public static List<SteamGameInfo> LoadEpicGames(string manifestsDir)
    {
        var list = new List<SteamGameInfo>();
        if (!Directory.Exists(manifestsDir)) return list;
        foreach (string file in Directory.EnumerateFiles(manifestsDir, "*.item"))
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file));
                var m = json.RootElement;
                string Str(string key) => m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                bool Bool(string key) => m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

                if (Bool("bIsIncompleteInstall")) continue;
                if (m.TryGetProperty("AppCategories", out var cats) && cats.ValueKind == JsonValueKind.Array &&
                    !cats.EnumerateArray().Any(c => string.Equals(c.GetString(), "games", StringComparison.OrdinalIgnoreCase)))
                    continue;

                string appName = Str("AppName"), ns = Str("CatalogNamespace"), itemId = Str("CatalogItemId");
                string display = Str("DisplayName");
                if (appName.Length == 0 || display.Length == 0) continue;
                string exe = Path.Combine(Str("InstallLocation"), Str("LaunchExecutable"));
                long size = m.TryGetProperty("InstallSize", out var sz) && sz.TryGetInt64(out long b) ? b : 0;

                ImageSource? icon = File.Exists(exe) ? Win32Interop.ExtractShellIcon(exe, true) : null;
                list.Add(new SteamGameInfo
                {
                    AppId = StableId("epic:" + appName),
                    Name = display,
                    Source = "Epic",
                    LaunchUri = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(itemId)}%3A{Uri.EscapeDataString(appName)}?action=launch&silent=true",
                    SizeOnDiskBytes = size,
                    IconImage = icon,
                    PosterArt = icon,
                    IconPath = File.Exists(exe) ? exe : null,
                });
            }
            catch (Exception ex) { Debug.WriteLine("[Games] epic manifest " + file + ": " + ex.Message); }
        }
        return list;
    }

    /// <summary>
    /// Games from the per-user Epic launcher: "installations.jsonl" (one JSON object per line, the first a header) gives the
    /// folder and the namespace/item/app ids; the launcher's catalog cache gives the title, categories and cover art.
    /// With <paramref name="artCacheDir"/> the tall cover is downloaded once and kept there; null skips any download.
    /// </summary>
    public static List<SteamGameInfo> LoadEpicV2Games(string dataDir, string? artCacheDir)
    {
        var list = new List<SteamGameInfo>();
        string installs = Path.Combine(dataDir, "installations.jsonl");
        if (!File.Exists(installs)) return list;

        JsonDocument? catalog = null;
        string catalogPath = Path.Combine(dataDir, @"cache\prod\catalog-cache.json");
        try { if (File.Exists(catalogPath)) catalog = JsonDocument.Parse(File.ReadAllText(catalogPath)); } catch { }
        var sizes = ReadEpicSizes(Path.Combine(dataDir, @"cache\disk-size-cache.json"));
        try
        {
            foreach (string line in File.ReadLines(installs))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var json = JsonDocument.Parse(line);
                    var m = json.RootElement;
                    string Str(string key) => m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    string ns = Str("namespace"), itemId = Str("itemId"), appName = Str("artifactId"), dir = Str("dir");
                    if (ns.Length == 0 || itemId.Length == 0 || appName.Length == 0) continue; // header line
                    if (m.TryGetProperty("complete", out var c) && c.ValueKind == JsonValueKind.False) continue;
                    if (!Directory.Exists(dir)) continue;

                    string title = Path.GetFileName(dir.TrimEnd('\\'));
                    string? coverUrl = null;
                    if (catalog != null && (catalog.RootElement.TryGetProperty("items", out var entries) || catalog.RootElement.TryGetProperty("entries", out entries)) &&
                        entries.TryGetProperty(itemId, out var entry) && entry.TryGetProperty("item", out var item))
                    {
                        if (item.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Array &&
                            !cats.EnumerateArray().Any(x => x.TryGetProperty("path", out var p) && p.GetString() == "games"))
                            continue;
                        if (item.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } tt) title = tt;
                        if (item.TryGetProperty("keyImages", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
                            coverUrl = imgs.EnumerateArray()
                                .Where(x => x.TryGetProperty("type", out var ty) && ty.GetString() == "DieselGameBoxTall")
                                .Select(x => x.TryGetProperty("url", out var u) ? u.GetString() : null)
                                .FirstOrDefault(u => u != null && u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
                    }

                    string exe = Path.Combine(dir, Str("launchExecutable"));
                    bool hasExe = Str("launchExecutable").Length > 0 && File.Exists(exe);
                    ImageSource? icon = hasExe ? Win32Interop.ExtractShellIcon(exe, true) : null;
                    string? coverPath = artCacheDir != null ? CachedArt(coverUrl, artCacheDir, "epic-" + itemId) : null;
                    var cover = LoadBitmap(coverPath, 236);
                    list.Add(new SteamGameInfo
                    {
                        AppId = StableId("epic:" + appName),
                        Name = title,
                        Source = "Epic",
                        LaunchUri = $"com.epicgames.launcher://apps/{Uri.EscapeDataString(ns)}%3A{Uri.EscapeDataString(itemId)}%3A{Uri.EscapeDataString(appName)}?action=launch&silent=true",
                        SizeOnDiskBytes = sizes.TryGetValue(appName, out long size) ? size : 0,
                        IconImage = icon,
                        IconPath = hasExe ? exe : null,
                        CoverImagePath = coverPath,
                        CoverImage = cover,
                        PosterArt = cover == null ? icon : null,
                    });
                }
                catch (Exception ex) { Debug.WriteLine("[Games] epic install entry: " + ex.Message); }
            }
        }
        finally { catalog?.Dispose(); }
        return list;
    }

    private static Dictionary<string, long> ReadEpicSizes(string path)
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path)) return map;
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (!json.RootElement.TryGetProperty("entries", out var entries)) return map;
            foreach (var e in entries.EnumerateArray())
                if (e.TryGetProperty("app_id", out var id) && id.TryGetProperty("appName", out var n) &&
                    e.TryGetProperty("bytes", out var b) && b.TryGetDouble(out double bytes))
                    map[n.GetString() ?? ""] = (long)bytes;
        }
        catch { }
        return map;
    }

    /// <summary>Downloads a store image once (resized by the CDN) and returns the local file, or null.</summary>
    private static string? CachedArt(string? url, string cacheDir, string key)
    {
        if (url == null) return null;
        string file = Path.Combine(cacheDir, key + ".jpg");
        if (File.Exists(file)) return file;
        try
        {
            Directory.CreateDirectory(cacheDir);
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            byte[] bytes = http.GetByteArrayAsync(url + "?h=354&w=236&resize=1").GetAwaiter().GetResult();
            if (bytes.Length < 512) return null;
            File.WriteAllBytes(file + ".tmp", bytes);
            File.Move(file + ".tmp", file, true);
            return file;
        }
        catch (Exception ex) { Debug.WriteLine("[Games] art download: " + ex.Message); return null; }
    }

    // ---------------- helpers ----------------

    /// <summary>Negative id from the store key, so it never collides with a Steam app id and stays stable between reads.</summary>
    private static int StableId(string key)
    {
        unchecked
        {
            int h = (int)2166136261;
            foreach (char c in key) h = (h ^ c) * 16777619;
            return -(Math.Abs(h % 1_000_000_000) + 1);
        }
    }

    private static BitmapImage? LoadBitmap(string? path, int decodeWidth)
    {
        if (path == null) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = decodeWidth;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }
}
