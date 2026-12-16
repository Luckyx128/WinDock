using WinDock.Services;
using Xunit;

namespace WinDock.Tests;

public class UpdateTests
{
    private static string Release(string tag, bool draft = false, bool pre = false, string zip = "WinDock-9.1.0-win-x64.zip") =>
        $"{{\"tag_name\":\"{tag}\",\"draft\":{(draft ? "true" : "false")},\"prerelease\":{(pre ? "true" : "false")},\"html_url\":\"https://github.com/x/y/releases/tag/{tag}\"," +
        $"\"assets\":[{{\"name\":\"{zip}\",\"size\":6700000,\"browser_download_url\":\"https://example.invalid/{zip}\"}}," +
        $"{{\"name\":\"{zip}.sha256\",\"browser_download_url\":\"https://example.invalid/{zip}.sha256\"}}]}}";

    [Fact]
    public void Reads_version_zip_and_checksum()
    {
        var r = UpdateService.ParseRelease(Release("v9.1.0"));
        Assert.NotNull(r);
        Assert.Equal(new Version(9, 1, 0), r!.Version);
        Assert.EndsWith("WinDock-9.1.0-win-x64.zip", r.ZipUrl);
        Assert.EndsWith(".sha256", r.Sha256Url);
        Assert.Equal(6700000, r.ZipSize);
        Assert.True(UpdateService.IsNewer(r));
    }

    [Theory]
    [InlineData("v9.1.0", true, false)]
    [InlineData("v9.1.0", false, true)]
    [InlineData("nightly", false, false)]
    public void Drafts_prereleases_and_odd_tags_are_ignored(string tag, bool draft, bool pre) =>
        Assert.Null(UpdateService.ParseRelease(Release(tag, draft, pre)));

    [Fact]
    public void Release_without_the_app_zip_is_ignored() =>
        Assert.Null(UpdateService.ParseRelease(Release("v9.1.0", zip: "source.tar.gz")));

    [Fact]
    public void Same_or_older_version_is_not_an_update()
    {
        var current = UpdateService.CurrentVersion;
        Assert.False(UpdateService.IsNewer(UpdateService.ParseRelease(Release("v" + current.ToString(3)))));
        Assert.False(UpdateService.IsNewer(UpdateService.ParseRelease(Release("v0.1.0"))));
        Assert.False(UpdateService.IsNewer(null));
    }

    [Fact]
    public void Apply_script_waits_copies_and_restarts()
    {
        string s = UpdateService.BuildScript(1234, @"C:\t\files", @"C:\Apps\WinDock", @"C:\t");
        Assert.Contains("PID eq 1234", s);
        Assert.Contains(@"robocopy ""C:\t\files"" ""C:\Apps\WinDock"" /E", s);
        Assert.Contains(@"start """" ""C:\Apps\WinDock\WinDock.exe""", s);
        Assert.True(s.IndexOf("robocopy", StringComparison.Ordinal) > s.IndexOf(":wait", StringComparison.Ordinal));
    }

    [Fact]
    public void Test_runs_count_as_development_builds() => Assert.True(UpdateService.IsDevelopmentBuild);
}
