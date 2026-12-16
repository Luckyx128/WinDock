using WinDock.Services;
using Xunit;

namespace WinDock.Tests;

/// <summary>AI usage from sample logs in a temp "home" (the user's real ~/.claude and ~/.codex are never read).</summary>
public sealed class AiUsageTests : IDisposable
{
    private readonly string _home = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "windock-ai-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    public void Dispose() { try { Directory.Delete(_home, true); } catch { } }

    private static string Claude(DateTime utc, string id, long input, long output, string model = "claude-opus-5-5") =>
        $"{{\"type\":\"assistant\",\"requestId\":\"r-{id}\",\"timestamp\":\"{utc:O}\",\"message\":{{\"id\":\"{id}\",\"model\":\"{model}\",\"usage\":{{\"input_tokens\":{input},\"output_tokens\":{output}}}}}}}";

    [Fact]
    public void No_logs_means_no_providers()
    {
        var snap = new AiUsageService(_home).GetUsageSnapshot();
        Assert.Empty(snap.Providers);
        Assert.Equal("Nenhuma IA instalada", snap.ActiveModelSummary);
    }

    [Fact]
    public void Claude_counts_today_and_skips_duplicates()
    {
        string dir = Directory.CreateDirectory(Path.Combine(_home, ".claude", "projects", "p")).FullName;
        var now = DateTime.UtcNow;
        File.WriteAllLines(Path.Combine(dir, "s.jsonl"), new[]
        {
            Claude(now.AddMinutes(-30), "a", 100, 50),
            Claude(now.AddMinutes(-30), "a", 100, 50), // same message logged twice
            Claude(now.AddMinutes(-1), "b", 10, 5),
            "{\"type\":\"user\",\"message\":{\"content\":\"oi\"}}",
        });

        var claude = Assert.Single(new AiUsageService(_home).GetUsageSnapshot().Providers);
        Assert.Equal("Claude", claude.ProviderName);
        Assert.Equal(2, claude.MessagesToday);
        Assert.Equal(165, claude.TokensToday);
        Assert.True(claude.IsActiveNow);
        Assert.Equal("Opus 5.5", claude.TopModel);
        Assert.Equal(100, claude.WindowPercent); // the current block is the largest one seen
    }

    [Fact]
    public void Codex_reads_the_real_rate_limit_windows()
    {
        string dir = Directory.CreateDirectory(Path.Combine(_home, ".codex", "sessions", "2026")).FullName;
        string ts = DateTime.UtcNow.AddMinutes(-2).ToString("O");
        File.WriteAllText(Path.Combine(dir, "rollout-1.jsonl"),
            $"{{\"timestamp\":\"{ts}\",\"payload\":{{\"type\":\"token_count\",\"info\":{{\"last_token_usage\":{{\"total_tokens\":1200}}}}," +
            "\"rate_limits\":{\"primary\":{\"used_percent\":42.5,\"window_minutes\":300},\"secondary\":{\"used_percent\":10}}}}\n");

        var codex = Assert.Single(new AiUsageService(_home).GetUsageSnapshot().Providers);
        Assert.Equal("Codex", codex.ProviderName);
        Assert.Equal(1200, codex.TokensToday);
        Assert.True(codex.HasWindow);
        Assert.Equal(42.5, codex.WindowPercent);
        Assert.Equal("Janela de 5h", codex.WindowLabel);
        Assert.Equal(10, codex.SecondaryPercent);
    }

    [Theory]
    [InlineData("claude-opus-5-5", "Opus 5.5")]
    [InlineData("claude-haiku-5-5-20261001", "Haiku 5.5")]
    [InlineData("claude-fable-5-2", "Fable 5.2")]
    [InlineData("", "")]
    public void Model_names_are_readable(string id, string expected) => Assert.Equal(expected, AiUsageService.PrettyModel(id));
}
