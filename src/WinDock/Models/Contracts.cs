using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace WinDock.Models;

public enum BarEdge
{
    Top = 1,
    Bottom = 3
}

public enum WidgetSize
{
    Size1x1 = 1,
    Size1x2 = 2,
    Size1x3 = 3
}

public sealed class DockShortcut
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string? IconPath { get; set; }
    public bool IsCustomIcon { get; set; }
}

public sealed class DockTheme
{
    public string Id { get; set; } = "default-dark";
    public string Name { get; set; } = "Dark Modern";
    public string BackgroundColorHex { get; set; } = "#E61A1C23";
    public string BorderColorHex { get; set; } = "#33FFFFFF";
    public string AccentColorHex { get; set; } = "#007ACC";
    public string TextColorHex { get; set; } = "#FFFFFFFF";
    public string CardBackgroundColorHex { get; set; } = "#262A35";
    public double BlurRadius { get; set; } = 20.0;
    public double Opacity { get; set; } = 0.95;
}

public sealed class AppWindowInfo
{
    public IntPtr Handle { get; init; }
    public string Title { get; init; } = string.Empty;
    public string ProcessName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public ImageSource? Icon { get; init; }
    public bool IsFocused { get; init; }
    public bool IsMinimized { get; init; }
}

public sealed class HardwareMetrics
{
    public double CpuPercent { get; init; }
    public double GpuPercent { get; init; }
    public double RamPercent { get; init; }
    public double RamUsedGb { get; init; }
    public double RamTotalGb { get; init; }
    /// <summary>Main GPU (most dedicated memory); 0 when the driver does not report it.</summary>
    public string GpuName { get; init; } = string.Empty;
    public double GpuTemperatureC { get; init; }
    public double VramUsedGb { get; init; }
    public double VramTotalGb { get; init; }
    public bool HasGpuTemperature => GpuTemperatureC > 0;
    public bool HasVram => VramTotalGb > 0;
    public double VramPercent => VramTotalGb > 0 ? Math.Clamp(VramUsedGb * 100.0 / VramTotalGb, 0, 100) : 0;
}

public sealed class MediaPlaybackStatus
{
    public string SessionId { get; init; } = string.Empty;
    public string Title { get; init; } = "Nenhuma mídia ativa";
    public string Artist { get; init; } = string.Empty;
    public string AlbumTitle { get; init; } = string.Empty;
    public string SourceApp { get; init; } = string.Empty;
    public bool HasActiveMedia { get; init; }
    public bool IsYouTube { get; init; }
    public string PlaybackStatus { get; init; } = "Stopped";
    public bool IsPlaying { get; init; }
    public TimeSpan Position { get; init; } = TimeSpan.Zero;
    public TimeSpan Duration { get; init; } = TimeSpan.Zero;
    public ImageSource? Thumbnail { get; init; }
    public double ProgressPercent => Duration.TotalMilliseconds > 0
        ? Math.Clamp(Position.TotalMilliseconds * 100.0 / Duration.TotalMilliseconds, 0.0, 100.0)
        : 0.0;
    public string PositionFormatted => Position.TotalHours >= 1.0
        ? Position.ToString(@"h\:mm\:ss")
        : Position.ToString(@"mm\:ss");
    public string DurationFormatted => Duration.TotalHours >= 1.0
        ? Duration.ToString(@"h\:mm\:ss")
        : Duration.ToString(@"mm\:ss");
}

public sealed class MediaInfo
{
    public bool HasActiveMedia { get; init; }
    public string Title { get; init; } = "Nenhuma mídia ativa";
    public string Artist { get; init; } = string.Empty;
    public string SourceApp { get; init; } = string.Empty;
    public bool IsYouTube { get; init; }
    public string PlaybackStatus { get; init; } = "Stopped";
    public bool IsPlaying { get; init; }
    public TimeSpan Position { get; init; } = TimeSpan.Zero;
    public TimeSpan Duration { get; init; } = TimeSpan.Zero;
    public ImageSource? Thumbnail { get; init; }
    public string SessionId { get; init; } = string.Empty;
    public double ProgressPercent => Duration.TotalMilliseconds > 0
        ? Math.Clamp(Position.TotalMilliseconds * 100.0 / Duration.TotalMilliseconds, 0.0, 100.0)
        : 0.0;
    public string PositionFormatted => Position.TotalHours >= 1.0
        ? Position.ToString(@"h\:mm\:ss")
        : Position.ToString(@"mm\:ss");
    public string DurationFormatted => Duration.TotalHours >= 1.0
        ? Duration.ToString(@"h\:mm\:ss")
        : Duration.ToString(@"mm\:ss");
}

public sealed class SystemTrayStatus
{
    public bool HasBattery { get; init; }
    public int BatteryPercent { get; init; } = 100;
    public bool IsCharging { get; init; }
    public string BatteryStatusSummary { get; init; } = "100%";
    public string PowerLineStatus { get; init; } = "Online";

    public bool IsNetworkConnected { get; init; }
    public bool IsEthernet { get; init; }
    public bool IsWifi { get; init; }
    public bool ShowEthernetIcon => !IsWifi;
    public bool ShowWifiIcon => IsWifi;
    public string NetworkName { get; init; } = string.Empty;
    public string NetworkStatusSummary { get; init; } = "Conectado";

    public int MasterVolumePercent { get; init; } = 50;
    public bool IsMasterMuted { get; init; }
    public string VolumeStatusSummary { get; init; } = "50%";
}

public sealed class SteamGameInfo
{
    public int AppId { get; init; }
    public string Name { get; init; } = string.Empty;
    public long LastPlayedUnix { get; init; }
    public long SizeOnDiskBytes { get; init; }
    public int StateFlags { get; init; } = 4;
    public long BytesToDownload { get; init; }
    public long BytesDownloaded { get; init; }
    public string? IconPath { get; init; }
    public string? HeaderImagePath { get; init; }
    public string? LogoImagePath { get; init; }
    public string? CoverImagePath { get; init; }
    public ImageSource? IconImage { get; init; }
    public ImageSource? HeaderImage { get; init; }
    public ImageSource? LogoImage { get; init; }
    public ImageSource? CoverImage { get; init; }
    /// <summary>Store the game comes from: "Steam", "Xbox" or "Epic".</summary>
    public string Source { get; init; } = "Steam";
    /// <summary>Non-Steam games: what opens the game (shell:AppsFolder AUMID or a launcher URI).</summary>
    public string? LaunchUri { get; init; }
    /// <summary>Non-Steam games without a vertical cover: square art shown over a blurred copy of itself.</summary>
    public ImageSource? PosterArt { get; init; }
    public bool IsSteam => Source == "Steam";

    public bool IsDownloading => StateFlags != 4 && BytesToDownload > 0 && BytesDownloaded < BytesToDownload;
    public double DownloadPercent => BytesToDownload > 0 ? Math.Clamp(BytesDownloaded * 100.0 / BytesToDownload, 0.0, 100.0) : 100.0;
    public string SizeFormatted
    {
        get
        {
            if (SizeOnDiskBytes <= 0) return IsSteam ? "0 GB" : Source;
            double gb = SizeOnDiskBytes / (1024.0 * 1024.0 * 1024.0);
            return gb >= 1.0 ? $"{gb:0.0} GB" : $"{SizeOnDiskBytes / (1024.0 * 1024.0):0} MB";
        }
    }
    public string LastPlayedText
    {
        get
        {
            if (LastPlayedUnix <= 0) return IsSteam ? "Nunca jogado" : "sem registro";
            var dt = DateTimeOffset.FromUnixTimeSeconds(LastPlayedUnix).ToLocalTime();
            var diff = DateTimeOffset.Now - dt;
            if (diff.TotalMinutes < 60) return "Hoje";
            if (diff.TotalHours < 24) return "Hoje";
            if (diff.TotalDays < 2) return "Ontem";
            if (diff.TotalDays < 30) return $"Há {(int)diff.TotalDays} dias";
            return dt.ToString("dd/MM/yyyy");
        }
    }
}

public sealed class SteamStatus
{
    public bool IsInstalled { get; init; }
    public bool IsRunning { get; init; }
    public int RunningAppId { get; init; }
    public string RunningGameName { get; init; } = string.Empty;
    public string PersonaName { get; init; } = "Luckyx";
    public ImageSource? SteamClientIcon { get; init; }
    public IReadOnlyList<SteamGameInfo> InstalledGames { get; init; } = Array.Empty<SteamGameInfo>();
    public SteamGameInfo? LastPlayedGame { get; init; }
    public SteamGameInfo? ActiveDownloadGame { get; init; }
    public SteamGameInfo? LargestGame { get; init; }
    public long TotalStorageBytes { get; init; }
    public string TotalStorageFormatted
    {
        get
        {
            if (TotalStorageBytes <= 0) return "0 GB";
            double gb = TotalStorageBytes / (1024.0 * 1024.0 * 1024.0);
            return $"{gb:0.0} GB";
        }
    }
}

public sealed class AiProviderUsage
{
    public string ProviderName { get; init; } = string.Empty;
    /// <summary>Lucide icon name.</summary>
    public string IconKind { get; init; } = "sparkles";
    public bool IsActiveNow { get; init; }
    public int MessagesToday { get; init; }
    public long TokensToday { get; init; }
    public string TopModel { get; init; } = string.Empty;

    /// <summary>Current usage window (Claude: 5h block; Codex: primary rate-limit window). 0..100.</summary>
    public double WindowPercent { get; init; }
    public string WindowLabel { get; init; } = string.Empty;
    /// <summary>True when WindowPercent is our estimate (Claude), false when it is the provider's own number (Codex).</summary>
    public bool WindowIsEstimate { get; init; }
    public DateTime? WindowResetsAt { get; init; }
    public bool HasWindow { get; init; }

    /// <summary>Codex weekly window (secondary rate limit).</summary>
    public bool HasSecondary { get; init; }
    public double SecondaryPercent { get; init; }
    public string SecondaryLabel { get; init; } = string.Empty;
    public DateTime? SecondaryResetsAt { get; init; }

    public string TokensTodayText => AiFormat.Tokens(TokensToday);
    public string MessagesTodayText => MessagesToday == 1 ? "1 mensagem" : $"{MessagesToday:N0} mensagens";
    public string WindowPercentText => (WindowIsEstimate ? "~" : string.Empty) + $"{WindowPercent:0}%";
    public string WindowResetText => AiFormat.ResetsIn(WindowResetsAt);
    public string SecondaryPercentText => $"{SecondaryPercent:0}%";
    public string SecondaryResetText => AiFormat.ResetsIn(SecondaryResetsAt);
    public string WindowHint => WindowIsEstimate
        ? "Estimativa: consumo deste bloco de 5h comparado com o maior bloco já registrado (não é o limite oficial)."
        : "Porcentagem informada pelo próprio provedor.";
}

public static class AiFormat
{
    private static readonly System.Globalization.CultureInfo PtBr = new("pt-BR");

    public static string Tokens(long n) => n switch
    {
        >= 1_000_000_000 => (n / 1e9).ToString("0.0", PtBr) + " bi tokens",
        >= 1_000_000 => (n / 1e6).ToString("0.0", PtBr) + " mi tokens",
        >= 1_000 => (n / 1e3).ToString("0", PtBr) + " mil tokens",
        _ => n + " tokens",
    };

    public static string ResetsIn(DateTime? at)
    {
        if (at == null) return string.Empty;
        var left = at.Value - DateTime.Now;
        if (left <= TimeSpan.Zero) return "renovado";
        if (left.TotalDays >= 1) return $"renova em {(int)left.TotalDays}d {left.Hours}h";
        return left.TotalHours >= 1 ? $"renova em {(int)left.TotalHours}h {left.Minutes:00}m" : $"renova em {left.Minutes}m";
    }
}

public sealed class AiUsageSnapshot
{
    /// <summary>Messages (model replies) today, all providers.</summary>
    public int TotalInteractionsToday { get; init; }
    /// <summary>Short text for the dock (e.g. "~42%" of the 5h window).</summary>
    public string DockShortText { get; init; } = "–";
    public string DockLongText { get; init; } = "IA inativa";
    public string ActiveModelSummary { get; init; } = "Inativo";
    public IReadOnlyList<AiProviderUsage> Providers { get; init; } = Array.Empty<AiProviderUsage>();
}

public sealed class DiscordStatus
{
    public bool IsRunning { get; init; }
    public bool IsIpcAvailable { get; init; }
    public string ActivitySummary { get; init; } = "Offline";
    public IntPtr MainWindowHandle { get; init; }
    public int MentionCount { get; init; }
    public string ChannelName { get; init; } = string.Empty;
    public string ServerName { get; init; } = string.Empty;
    public string ServerInitials { get; init; } = "DC";
    public bool IsInVoiceCall { get; init; }
    public TimeSpan VoiceCallDuration { get; init; } = TimeSpan.Zero;
    public string VoiceCallDurationFormatted { get; init; } = "00:00";
    public bool IsVoiceSpeaking { get; init; }
    public bool IsMuted { get; init; }
    public bool IsDeafened { get; init; }
    public ImageSource? DiscordClientIcon { get; init; }
}

public sealed class RecycleBinStatus
{
    public long ItemCount { get; init; }
    public long TotalSizeBytes { get; init; }
    public bool IsEmpty => ItemCount <= 0 && TotalSizeBytes <= 0;

    public string FormattedSize
    {
        get
        {
            if (TotalSizeBytes <= 0) return "0 B";
            if (TotalSizeBytes < 1024) return $"{TotalSizeBytes} B";
            double kb = TotalSizeBytes / 1024.0;
            if (kb < 1024) return $"{kb:0.0} KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return $"{mb:0.0} MB";
            double gb = mb / 1024.0;
            return $"{gb:0.0} GB";
        }
    }
}

public sealed class WeatherStatus
{
    public double TemperatureC { get; init; } = 24.0;
    public string ConditionText { get; init; } = "Ensolarado";
    public string CityName { get; init; } = "São Paulo";
    public string WeatherIconKind { get; init; } = "sun";
    public DateTime LastUpdated { get; init; } = DateTime.Now;
    public bool IsSuccess { get; init; } = true;
    public string TemperatureFormatted => $"{Math.Round(TemperatureC)}°C";
}

public enum PomodoroMode
{
    Focus = 0,
    ShortBreak = 1,
    LongBreak = 2
}

public enum PomodoroState
{
    Stopped = 0,
    Running = 1,
    Paused = 2
}

public sealed class PomodoroStatus
{
    public PomodoroState State { get; init; } = PomodoroState.Stopped;
    public PomodoroMode Mode { get; init; } = PomodoroMode.Focus;
    public TimeSpan RemainingTime { get; init; } = TimeSpan.FromMinutes(25);
    public TimeSpan TotalDuration { get; init; } = TimeSpan.FromMinutes(25);
    public double ProgressPercent { get; init; } = 100.0;
    public int CompletedSessions { get; init; } = 0;
    public bool IsRunning => State == PomodoroState.Running;
    public bool IsPaused => State == PomodoroState.Paused;
    public bool IsFocus => Mode == PomodoroMode.Focus;
    public bool IsBreak => Mode == PomodoroMode.ShortBreak || Mode == PomodoroMode.LongBreak;
    public string FormattedTime => RemainingTime.TotalHours >= 1
        ? RemainingTime.ToString(@"h\:mm\:ss")
        : RemainingTime.ToString(@"mm\:ss");
    public string ModeLabel => Mode switch
    {
        PomodoroMode.Focus => "Foco",
        PomodoroMode.ShortBreak => "Pausa Curta",
        PomodoroMode.LongBreak => "Pausa Longa",
        _ => "Foco"
    };
    public string IconKind => Mode == PomodoroMode.Focus ? "timer" : "coffee";
}

