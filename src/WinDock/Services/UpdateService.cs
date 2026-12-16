using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace WinDock.Services;

/// <summary>A published release: tag vX.Y.Z with the zip made by tools/publish.ps1.</summary>
public sealed record UpdateRelease(Version Version, string Tag, string PageUrl, string ZipUrl, long ZipSize, string? Sha256Url);

/// <summary>
/// Updates from the GitHub releases of the project: reads the latest release, compares its tag with this build's
/// version, downloads "WinDock-&lt;version&gt;-win-x64.zip", checks its SHA-256 (when the release has the .sha256 file),
/// and swaps the files after the dock exits. Only an installed copy updates itself, never a development build.
/// </summary>
public sealed class UpdateService
{
    public const string Repo = "Luckyx128/WinDock";
    private const string LatestUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static string InstallDir => AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

    /// <summary>A build from the source tree (bin\Debug or bin\Release) is updated by the developer, not by the app.</summary>
    public static bool IsDevelopmentBuild =>
        InstallDir.Contains(@"\bin\Debug", StringComparison.OrdinalIgnoreCase) ||
        InstallDir.Contains(@"\bin\Release", StringComparison.OrdinalIgnoreCase) ||
        InstallDir.Contains(@"\dist\", StringComparison.OrdinalIgnoreCase);

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("WinDock-Updater");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    /// <summary>The latest release, or null when there is none (or it has no zip for this app).</summary>
    public async Task<UpdateRelease?> GetLatestAsync()
    {
        using var response = await Http.GetAsync(LatestUrl).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null; // no release published yet
        response.EnsureSuccessStatusCode();
        return ParseRelease(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    /// <summary>Reads a GitHub "release" JSON. Drafts, pre-releases and tags that are not versions are ignored.</summary>
    internal static UpdateRelease? ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
        string tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) return null;
        string page = r.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";

        string? zipUrl = null, shaUrl = null;
        long size = 0;
        if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                string name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
                if (name.StartsWith("WinDock-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase))
                {
                    zipUrl = url;
                    size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long sz) ? sz : 0;
                }
                else if (name.EndsWith("-win-x64.zip.sha256", StringComparison.OrdinalIgnoreCase)) shaUrl = url;
            }
        }
        if (zipUrl == null) return null;
        return new UpdateRelease(new Version(version.Major, version.Minor, Math.Max(0, version.Build)), tag, page, zipUrl, size, shaUrl);
    }

    public static bool IsNewer(UpdateRelease? release) => release != null && release.Version > CurrentVersion;

    /// <summary>
    /// Downloads and checks the release, unpacks it next to the temp folder and starts a small script that waits for
    /// this process to exit, copies the new files over the install folder and starts the dock again.
    /// The caller then shuts the app down.
    /// </summary>
    public async Task PrepareInstallAsync(UpdateRelease release, IProgress<string>? progress = null)
    {
        if (IsDevelopmentBuild) throw new InvalidOperationException("Cópia de desenvolvimento: atualize pelo código.");

        string work = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "windock-update-" + release.Version)).FullName;
        string zip = Path.Combine(work, "update.zip");
        progress?.Report("Baixando…");
        await using (var file = File.Create(zip))
        await using (var stream = await Http.GetStreamAsync(release.ZipUrl).ConfigureAwait(false))
            await stream.CopyToAsync(file).ConfigureAwait(false);

        if (release.Sha256Url != null)
        {
            progress?.Report("Conferindo…");
            string expected = (await Http.GetStringAsync(release.Sha256Url).ConfigureAwait(false)).Split(' ', '\t', '\n')[0].Trim().ToLowerInvariant();
            string actual;
            await using (var f = File.OpenRead(zip)) actual = Convert.ToHexString(await SHA256.HashDataAsync(f).ConfigureAwait(false)).ToLowerInvariant();
            if (expected != actual) throw new InvalidDataException("O arquivo baixado não confere (SHA-256).");
        }

        progress?.Report("Preparando…");
        string unpacked = Path.Combine(work, "files");
        if (Directory.Exists(unpacked)) Directory.Delete(unpacked, true);
        ZipFile.ExtractToDirectory(zip, unpacked);
        if (!File.Exists(Path.Combine(unpacked, "WinDock.exe"))) throw new InvalidDataException("O pacote não contém WinDock.exe.");

        string script = Path.Combine(work, "apply.cmd");
        File.WriteAllText(script, BuildScript(Environment.ProcessId, unpacked, InstallDir, work), Encoding.ASCII);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = work });
    }

    /// <summary>Waits for the dock to exit (up to ~60 s), mirrors the new files in, restarts it and cleans up.</summary>
    internal static string BuildScript(int pid, string from, string to, string work) =>
        "@echo off\r\n" +
        "set n=0\r\n" +
        ":wait\r\n" +
        $"tasklist /FI \"PID eq {pid}\" | find \"{pid}\" >nul || goto copy\r\n" +
        "set /a n+=1\r\n" +
        "if %n% GEQ 60 goto end\r\n" +
        "timeout /t 1 /nobreak >nul\r\n" +
        "goto wait\r\n" +
        ":copy\r\n" +
        $"robocopy \"{from}\" \"{to}\" /E /R:3 /W:1 /NFL /NDL /NJH /NJS >nul\r\n" +
        $"start \"\" \"{Path.Combine(to, "WinDock.exe")}\"\r\n" +
        ":end\r\n" +
        $"rmdir /s /q \"{Path.Combine(work, "files")}\"\r\n" +
        $"del /q \"{Path.Combine(work, "update.zip")}\"\r\n";
}
