using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using WinDock.Models;

namespace WinDock.Services;

/// <summary>
/// Real AI usage from the local logs of each CLI, read incrementally (byte offset per file; only files whose size
/// changed are re-read; partial last lines wait for the next pass). Called from a background task.
/// <list type="bullet">
/// <item>Claude Code: ~/.claude/projects/**/*.jsonl, entries type=assistant with message.usage, deduplicated by
/// message.id + requestId. 5h blocks like ccusage: a block starts at the first message after 5h without activity,
/// floored to the hour, and lasts 5h. There is no official local percentage, so the window bar is an ESTIMATE: the
/// current block's tokens compared with the largest block seen.</item>
/// <item>Codex: ~/.codex/sessions/**/rollout-*.jsonl, last token_count event with rate_limits (real used_percent of
/// the 5h and weekly windows).</item>
/// <item>Gemini: no reliable local usage data, so it is not shown.</item>
/// </list>
/// Providers that are not installed are omitted.
/// </summary>
public sealed class AiUsageService : IAiUsageService
{
    private static readonly TimeSpan BlockLength = TimeSpan.FromHours(5);
    private static readonly TimeSpan ActiveThreshold = TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private readonly Dictionary<string, long> _offsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<ClaudeEntry> _claude = new();
    private bool _claudeSorted = true;
    private readonly string? _homeOverride;

    /// <param name="homeOverride">Folder used instead of the user profile (tests).</param>
    public AiUsageService(string? homeOverride = null) => _homeOverride = homeOverride;

    private readonly struct ClaudeEntry
    {
        public ClaudeEntry(DateTime time, long tokens, string model) { Time = time; Tokens = tokens; Model = model; }
        public DateTime Time { get; }
        public long Tokens { get; }
        public string Model { get; }
    }

    public AiUsageSnapshot GetUsageSnapshot()
    {
        lock (_gate)
        {
            string home = _homeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var providers = new List<AiProviderUsage>();

            string claudeRoot = Path.Combine(home, ".claude", "projects");
            if (Directory.Exists(claudeRoot)) providers.Add(ReadClaude(claudeRoot));

            string codexRoot = Path.Combine(home, ".codex", "sessions");
            if (Directory.Exists(codexRoot))
            {
                var codex = ReadCodex(codexRoot);
                if (codex != null) providers.Add(codex);
            }

            int messages = providers.Sum(p => p.MessagesToday);
            var lead = providers.FirstOrDefault(p => p.IsActiveNow) ?? providers.FirstOrDefault(p => p.HasWindow);
            string summary = providers.Count == 0 ? "Nenhuma IA instalada"
                : providers.Any(p => p.IsActiveNow) ? string.Join(" + ", providers.Where(p => p.IsActiveNow).Select(p => p.ProviderName)) + " ativo agora"
                : "Inativo agora";

            return new AiUsageSnapshot
            {
                TotalInteractionsToday = messages,
                ActiveModelSummary = summary,
                DockShortText = lead?.HasWindow == true ? lead.WindowPercentText : (messages > 0 ? messages.ToString() : "–"),
                DockLongText = lead?.HasWindow == true
                    ? $"{lead.WindowPercentText} · {lead.WindowResetText.Replace("renova em ", "")}"
                    : $"{messages} mensagens hoje",
                Providers = providers,
            };
        }
    }

    // ------------------------------------------------------------------ Claude Code

    private AiProviderUsage ReadClaude(string root)
    {
        foreach (string file in SafeFiles(root, "*.jsonl"))
        {
            ReadNewLines(file, line =>
            {
                if (!line.Contains("\"type\":\"assistant\"", StringComparison.Ordinal) || !line.Contains("\"usage\"", StringComparison.Ordinal)) return;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    if (!r.TryGetProperty("message", out var msg) || !msg.TryGetProperty("usage", out var usage)) return;
                    string id = msg.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                    string req = r.TryGetProperty("requestId", out var reqEl) ? reqEl.GetString() ?? "" : "";
                    if (id.Length > 0 && !_seen.Add(id + "|" + req)) return;
                    if (!r.TryGetProperty("timestamp", out var tsEl) || !DateTime.TryParse(tsEl.GetString(), null,
                            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var ts)) return;
                    long tokens = Num(usage, "input_tokens") + Num(usage, "output_tokens")
                                + Num(usage, "cache_creation_input_tokens") + Num(usage, "cache_read_input_tokens");
                    string model = msg.TryGetProperty("model", out var m) ? m.GetString() ?? "" : "";
                    if (model.StartsWith('<')) return; // synthetic entries
                    if (_claude.Count > 0 && ts < _claude[^1].Time) _claudeSorted = false;
                    _claude.Add(new ClaudeEntry(ts.ToLocalTime(), tokens, model));
                }
                catch (JsonException) { }
            });
        }

        if (!_claudeSorted)
        {
            _claude.Sort((a, b) => a.Time.CompareTo(b.Time));
            _claudeSorted = true;
        }

        DateTime now = DateTime.Now, today = now.Date;
        int messages = 0; long tokensToday = 0;
        var models = new Dictionary<string, int>();
        foreach (var e in _claude)
        {
            if (e.Time < today) continue;
            messages++; tokensToday += e.Tokens;
            models[e.Model] = models.GetValueOrDefault(e.Model) + 1;
        }

        // 5h blocks (ccusage style).
        DateTime? blockStart = null, blockEnd = null, last = null;
        long blockTokens = 0, maxBlock = 0;
        foreach (var e in _claude)
        {
            if (blockStart == null || e.Time >= blockEnd || (last != null && e.Time - last >= BlockLength))
            {
                maxBlock = Math.Max(maxBlock, blockTokens);
                blockStart = new DateTime(e.Time.Year, e.Time.Month, e.Time.Day, e.Time.Hour, 0, 0, DateTimeKind.Local);
                blockEnd = blockStart + BlockLength;
                blockTokens = 0;
            }
            blockTokens += e.Tokens;
            last = e.Time;
        }
        bool blockActive = blockEnd != null && now < blockEnd && last != null && now - last < BlockLength;
        long current = blockActive ? blockTokens : 0;
        maxBlock = Math.Max(maxBlock, blockTokens);

        return new AiProviderUsage
        {
            ProviderName = "Claude",
            IconKind = "sparkles",
            IsActiveNow = last != null && now - last.Value < ActiveThreshold,
            MessagesToday = messages,
            TokensToday = tokensToday,
            TopModel = PrettyModel(models.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault() ?? ""),
            HasWindow = true,
            WindowLabel = "Janela de 5h",
            WindowIsEstimate = true,
            WindowPercent = maxBlock > 0 ? Math.Min(100, current * 100.0 / maxBlock) : 0,
            WindowResetsAt = blockActive ? blockEnd : null,
        };
    }

    internal static string PrettyModel(string id)
    {
        if (string.IsNullOrEmpty(id)) return string.Empty;
        // claude-opus-5-5 -> Opus 5.5
        var parts = id.Replace("claude-", "").Split('-');
        if (parts.Length >= 1)
        {
            string name = char.ToUpperInvariant(parts[0][0]) + parts[0][1..];
            var version = parts.Skip(1).TakeWhile(p => p.All(char.IsDigit) && p.Length <= 2).ToArray();
            return version.Length > 0 ? $"{name} {string.Join('.', version)}" : name;
        }
        return id;
    }

    // ------------------------------------------------------------------ Codex

    private AiProviderUsage? ReadCodex(string root)
    {
        var files = SafeFiles(root, "rollout-*.jsonl").Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).ToList();
        if (files.Count == 0) return null;

        DateTime now = DateTime.Now, today = now.Date;
        int messages = 0; long tokens = 0;
        JsonElement? lastLimits = null; DateTime lastLimitsAt = DateTime.MinValue;
        foreach (var file in files.Where(f => f.LastWriteTime >= today).DefaultIfEmpty(files[0]))
        {
            if (file == null) continue;
            foreach (string line in ReadAllLinesShared(file.FullName))
            {
                if (!line.Contains("token_count", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var r = doc.RootElement;
                    DateTime ts = r.TryGetProperty("timestamp", out var t) && DateTime.TryParse(t.GetString(), out var p) ? p.ToLocalTime() : file.LastWriteTime;
                    var payload = r.TryGetProperty("payload", out var pl) ? pl : r;
                    if (ts >= today)
                    {
                        messages++;
                        if (payload.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object
                            && info.TryGetProperty("last_token_usage", out var ltu))
                            tokens += Num(ltu, "total_tokens");
                    }
                    if (payload.TryGetProperty("rate_limits", out var rl) && rl.ValueKind == JsonValueKind.Object && ts > lastLimitsAt)
                    {
                        lastLimits = rl.Clone();
                        lastLimitsAt = ts;
                    }
                }
                catch (JsonException) { }
            }
        }

        var usage = new AiProviderUsage
        {
            ProviderName = "Codex",
            IconKind = "square-terminal",
            IsActiveNow = now - files[0].LastWriteTime < ActiveThreshold,
            MessagesToday = messages,
            TokensToday = tokens,
        };
        if (lastLimits is not JsonElement limits) return usage;

        (double pct, DateTime? reset, int minutes) Window(string name)
        {
            if (!limits.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return (-1, null, 0);
            double pct = w.TryGetProperty("used_percent", out var u) ? u.GetDouble() : -1;
            int mins = w.TryGetProperty("window_minutes", out var wm) ? wm.GetInt32() : 0;
            DateTime? reset = null;
            if (w.TryGetProperty("resets_at", out var ra))
            {
                if (ra.ValueKind == JsonValueKind.Number) reset = DateTimeOffset.FromUnixTimeSeconds(ra.GetInt64()).LocalDateTime;
                else if (DateTime.TryParse(ra.GetString(), out var d)) reset = d.ToLocalTime();
            }
            else if (w.TryGetProperty("resets_in_seconds", out var rs)) reset = lastLimitsAt.AddSeconds(rs.GetDouble());
            return (pct, reset, mins);
        }

        var primary = Window("primary");
        var secondary = Window("secondary");
        return new AiProviderUsage
        {
            ProviderName = usage.ProviderName, IconKind = usage.IconKind, IsActiveNow = usage.IsActiveNow,
            MessagesToday = usage.MessagesToday, TokensToday = usage.TokensToday,
            HasWindow = primary.pct >= 0, WindowPercent = Math.Max(0, primary.pct), WindowIsEstimate = false,
            WindowLabel = primary.minutes > 0 ? $"Janela de {primary.minutes / 60}h" : "Janela atual",
            WindowResetsAt = primary.reset,
            HasSecondary = secondary.pct >= 0, SecondaryPercent = Math.Max(0, secondary.pct),
            SecondaryLabel = "Semanal", SecondaryResetsAt = secondary.reset,
        };
    }

    // ------------------------------------------------------------------ helpers

    private void ReadNewLines(string path, Action<string> onLine)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = _offsets.GetValueOrDefault(path);
            if (fs.Length < start) start = 0; // rewritten
            if (fs.Length == start) return;
            fs.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[fs.Length - start];
            int read = 0;
            while (read < buffer.Length)
            {
                int n = fs.Read(buffer, read, buffer.Length - read);
                if (n <= 0) break;
                read += n;
            }
            int lastNewline = Array.LastIndexOf(buffer, (byte)'\n', Math.Max(0, read - 1));
            if (lastNewline < 0) return; // only a partial line so far
            string text = Encoding.UTF8.GetString(buffer, 0, lastNewline + 1);
            foreach (string line in text.Split('\n'))
            {
                if (line.Length > 2) onLine(line);
            }
            _offsets[path] = start + lastNewline + 1;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static IEnumerable<string> ReadAllLinesShared(string path)
    {
        string text;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            text = reader.ReadToEnd();
        }
        catch { yield break; }
        foreach (string line in text.Split('\n')) yield return line;
    }

    private static IEnumerable<string> SafeFiles(string root, string pattern)
    {
        try { return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories).ToList(); }
        catch { return Array.Empty<string>(); }
    }

    private static long Num(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long n) ? n : 0;
}
