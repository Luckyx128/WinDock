using System;
using System.Collections.Generic;

namespace WinDock.Models;

public sealed class DockSettings
{
    public BarEdge Edge { get; set; } = BarEdge.Bottom;
    public double BarHeightDip { get; set; } = 48.0;
    public bool IsBarTransparent { get; set; } = false;
    public bool AutoHideNativeTaskbar { get; set; } = true;
    public bool AutoHideOnFullscreen { get; set; } = true;
    public bool ShowStartButton { get; set; } = true;
    public bool ShowSystemTrayCluster { get; set; } = true;
    public bool ShowTrayClock { get; set; } = true;
    public bool ShowRecycleBin { get; set; } = true;
    public bool ShowDownloads { get; set; } = true;
    /// <summary>Shelf (temporary drop area) item on the dock.</summary>
    public bool ShowShelf { get; set; } = true;
    /// <summary>Game mode: with a fullscreen app, pause animations, widgets and background queries.</summary>
    public bool AutoGameMode { get; set; } = true;
    /// <summary>Global shortcut (Alt+Space) opens the quick search bar.</summary>
    public bool QuickSearchEnabled { get; set; } = true;
    /// <summary>Small performance panel (CPU, GPU, VRAM) over fullscreen games.</summary>
    public bool ShowGamePerfOverlay { get; set; }
    /// <summary>Checks the GitHub releases for a newer version at startup and every 12 hours.</summary>
    public bool AutoCheckUpdates { get; set; } = true;
    /// <summary>Accent follows the wallpaper's dominant color.</summary>
    public bool AutoAccentFromWallpaper { get; set; }
    /// <summary>Between NightStartHour and DayStartHour the dock uses NightThemeId.</summary>
    public bool NightThemeEnabled { get; set; }
    public string NightThemeId { get; set; } = "grafite";
    public int NightStartHour { get; set; } = 19;
    public int DayStartHour { get; set; } = 7;
    public DockTheme Theme { get; set; } = new();
    public string SelectedThemeId { get; set; } = "dark-modern";
    public string SelectedAccentHex { get; set; } = "#007ACC";
    public bool AreDesktopWidgetsVisible { get; set; } = true;
    public bool IsDockWidgetsGalleryView { get; set; } = true;
    public List<string> DockOrderKeys { get; set; } = new();
    public List<DockShortcut> PinnedShortcuts { get; set; } = new();
    public List<string> EnabledWidgets { get; set; } = new()
    {
        "hardware",
        "media",
        "steam-jump-in",
        "discord"
    };
    public Dictionary<string, WidgetSize> WidgetSizes { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hardware"] = WidgetSize.Size1x2,
        ["media"] = WidgetSize.Size1x2,
        ["steam-jump-in"] = WidgetSize.Size1x2,
        ["steam-recent"] = WidgetSize.Size1x3,
        ["steam-downloads"] = WidgetSize.Size1x2,
        ["steam-now-playing"] = WidgetSize.Size1x2,
        ["steam-hub"] = WidgetSize.Size1x1,
        ["steam-storage"] = WidgetSize.Size1x2,
        ["discord"] = WidgetSize.Size1x1,
        ["discord-voice"] = WidgetSize.Size1x2,
        ["discord-controls"] = WidgetSize.Size1x2,
        ["discord-mentions"] = WidgetSize.Size1x1,
        ["discord-channel"] = WidgetSize.Size1x2,
        ["discord-hub"] = WidgetSize.Size1x2,
        ["ai"] = WidgetSize.Size1x1,
        ["clock"] = WidgetSize.Size1x2,
        ["calendar"] = WidgetSize.Size1x1,
        ["weather"] = WidgetSize.Size1x1,
        ["pomodoro"] = WidgetSize.Size1x2
    };
    public bool AreDesktopWidgetsPinned { get; set; } = true;

    public bool ShowDesktopHardwareWidget { get; set; } = true;
    public bool ShowDesktopMediaWidget { get; set; } = true;
    public bool ShowDesktopSteamWidget { get; set; } = true;
    public bool ShowDesktopDiscordWidget { get; set; } = true;
    public bool ShowDesktopAiWidget { get; set; } = true;
    public bool ShowDesktopCalendarWidget { get; set; } = true;
    public bool ShowDesktopWeatherWidget { get; set; } = true;
    public HalftoneWidgetSettings Halftone { get; set; } = new();
    public bool ShowDesktopPomodoroWidget { get; set; } = true;
    public double DesktopWidgetsWidthDip { get; set; } = 380.0;
    public bool IsDesktopWidgetEditMode { get; set; } = false;

    public double DesktopHardwareX { get; set; } = 1500.0;
    public double DesktopHardwareY { get; set; } = 30.0;
    public double DesktopHardwareWidth { get; set; } = 380.0;

    public double DesktopMediaX { get; set; } = 1500.0;
    public double DesktopMediaY { get; set; } = 290.0;
    public double DesktopMediaWidth { get; set; } = 380.0;

    public double DesktopSteamX { get; set; } = 30.0;
    public double DesktopSteamY { get; set; } = 30.0;
    public double DesktopSteamWidth { get; set; } = 680.0;

    public double DesktopDiscordX { get; set; } = 1500.0;
    public double DesktopDiscordY { get; set; } = 490.0;
    public double DesktopDiscordWidth { get; set; } = 380.0;

    public double DesktopAiX { get; set; } = 1500.0;
    public double DesktopAiY { get; set; } = 620.0;
    public double DesktopAiWidth { get; set; } = 380.0;

    public double DesktopCalendarX { get; set; } = 1500.0;
    public double DesktopCalendarY { get; set; } = 420.0;
    public double DesktopCalendarWidth { get; set; } = 380.0;

    public double DesktopWeatherX { get; set; } = 1500.0;
    public double DesktopWeatherY { get; set; } = 560.0;
    public double DesktopWeatherWidth { get; set; } = 380.0;

    public double DesktopPomodoroX { get; set; } = 1500.0;
    public double DesktopPomodoroY { get; set; } = 700.0;
    public double DesktopPomodoroWidth { get; set; } = 380.0;
}

/// <summary>Decorative animated halftone widget (desktop). Colors null = follow the theme.</summary>
public sealed class HalftoneWidgetSettings
{
    public bool IsVisible { get; set; } = false;
    public double X { get; set; } = 1120.0;
    public double Y { get; set; } = 600.0;
    public double Width { get; set; } = 300.0;
    public string? SourcePath { get; set; }
    public string? DotColorHex { get; set; }
    public string? BackgroundColorHex { get; set; }
    public double CellSize { get; set; } = 6.0;
    public bool RoundDots { get; set; } = true;
    public bool Invert { get; set; } = false;
    public double Speed { get; set; } = 1.0;
    public bool Ripple { get; set; } = true;
    public bool AudioReactive { get; set; }
    public bool Ascii { get; set; }
    /// <summary>0..1, 0.5 neutral.</summary>
    public double Contrast { get; set; } = 0.5;
    /// <summary>0..1: edge and outline emphasis.</summary>
    public double Detail { get; set; } = 0.5;
}
