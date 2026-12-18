using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinDock.Services;
using WinDock.ViewModels;
using WinDock.Views;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace WinDock.Snapshots;

/// <summary>
/// Off-screen visual check: builds the settings and desktop widgets windows, moves their content into a host window
/// placed far outside the desktop (never activated, not in the taskbar, not pinned to the desktop) and saves PNGs
/// with RenderTargetBitmap. Used to review the UI without disturbing the running WinDock or a game in front.
/// </summary>
public static class SnapshotRenderer
{
    public static void Run(string outputDir, bool widgetEditMode, string? themeId = null, string? accentHex = null, string? halftoneSource = null)
    {
        Directory.CreateDirectory(outputDir);
        try
        {
            RenderIconSheet(Path.Combine(outputDir, "icons.png"));

            var vm = new MainViewModel(
                new AppBarService(),
                new NativeTaskbarService(),
                new WindowTrackerService(),
                new HardwareMonitorService(),
                new MediaIntegrationService(),
                new SteamIntegrationService(),
                new AiUsageService(),
                new DiscordStatusService(),
                new DockSettingsService(),
                recycleBinService: new RecycleBinService(),
                weatherService: new WeatherService(),
                pomodoroService: new PomodoroService());

            // Optional theme/accent preview (in memory only: snapshot mode never saves settings).
            var theme = vm.AvailableThemes.FirstOrDefault(t => string.Equals(t.Id, themeId, StringComparison.OrdinalIgnoreCase));
            if (theme != null) vm.CurrentTheme = theme;
            if (!string.IsNullOrWhiteSpace(accentHex))
            {
                var color = (Color)System.Windows.Media.ColorConverter.ConvertFromString(accentHex);
                vm.CurrentAccent = vm.AvailableAccents.FirstOrDefault(a => a.Color == color) ?? vm.CurrentAccent;
            }

            vm.Halftone.IsVisible = true; // in memory only
            if (!string.IsNullOrWhiteSpace(halftoneSource)) vm.Halftone.SourcePath = halftoneSource;

            Pump(2500); // let telemetry, weather and Steam posters arrive

            // Settings: one PNG per sidebar section.
            var settings = new CustomizationWindow(vm);
            var settingsHost = HostOffscreen(settings, 920, 680);
            Pump(800);
            var sidebar = settings.FindName("SidebarList") as System.Windows.Controls.ListBox;
            int tabs = sidebar?.Items.Count ?? 1;
            for (int i = 0; i < tabs; i++)
            {
                settings.SelectTab(i);
                Pump(500);
                Save((FrameworkElement)settingsHost.Content, Path.Combine(outputDir, $"settings-{i}.png"), null);
            }
            Stage(outputDir, "settings done");
            settingsHost.Close();
            Stage(outputDir, "settings closed");

            // Desktop widgets over the real wallpaper, normal and edit (grid) mode.
            var area = SystemParameters.WorkArea;
            var widgets = new DesktopWidgetsWindow(vm, new AppBarService());
            Stage(outputDir, "widgets created");
            var widgetsHost = HostOffscreen(widgets, area.Width, area.Height);
            Stage(outputDir, "widgets hosted");
            var wallpaper = LoadWallpaper();
            Stage(outputDir, "wallpaper loaded");
            vm.IsDesktopWidgetEditMode = false;
            Pump(1200);
            Save((FrameworkElement)widgetsHost.Content, Path.Combine(outputDir, "widgets.png"), wallpaper);
            // Games showcase scrolled to the end, where the Xbox/Epic games follow the Steam ones.
            if (widgets.FindName("GamesScroller") is System.Windows.Controls.ScrollViewer games &&
                widgets.FindName("SteamCard") is FrameworkElement steamCard)
            {
                games.ScrollToRightEnd();
                Pump(400);
                Save(steamCard, Path.Combine(outputDir, "widgets-games.png"), null);
                File.WriteAllLines(Path.Combine(outputDir, "games-test.txt"),
                    vm.InstalledGames.Select(g => $"{g.Source}\t{g.Name}\t{g.LaunchUri}\tart={(g.CoverImage ?? g.PosterArt) != null}"));
                games.ScrollToLeftEnd();
                // Epic: sample manifests in a temp folder (a game and an app that must be skipped).
                string epicDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "windock-epic-" + Guid.NewGuid().ToString("N")[..8])).FullName;
                try
                {
                    File.WriteAllText(Path.Combine(epicDir, "a.item"), "{\"DisplayName\":\"Jogo Teste\",\"AppName\":\"Fig\",\"CatalogNamespace\":\"ns1\",\"CatalogItemId\":\"id1\",\"InstallLocation\":\"C:\\\\Nada\",\"LaunchExecutable\":\"x.exe\",\"InstallSize\":2147483648,\"AppCategories\":[\"public\",\"games\"]}");
                    File.WriteAllText(Path.Combine(epicDir, "b.item"), "{\"DisplayName\":\"Unreal Engine\",\"AppName\":\"UE_5\",\"AppCategories\":[\"engines\"]}");
                    var epic = GameLibraryService.LoadEpicGames(epicDir);
                    File.AppendAllLines(Path.Combine(outputDir, "games-test.txt"), new[]
                    {
                        $"epic-test count={epic.Count} (expect 1) name={epic.FirstOrDefault()?.Name} size={epic.FirstOrDefault()?.SizeFormatted}",
                        $"epic-test uri={epic.FirstOrDefault()?.LaunchUri} (expect com.epicgames.launcher://apps/ns1%3Aid1%3AFig?action=launch&silent=true)",
                    });
                }
                finally { try { Directory.Delete(epicDir, true); } catch { } }
            }
            vm.IsDesktopWidgetEditMode = true;
            Pump(800);
            Save((FrameworkElement)widgetsHost.Content, Path.Combine(outputDir, "widgets-grid.png"), wallpaper);
            vm.IsDesktopWidgetEditMode = widgetEditMode;
            widgetsHost.Close();

            RenderHalftone(outputDir, vm.Halftone.SourcePath);

            // Shelf panel, empty and with a few sample files (a preview service: the user's shelf is not read or written).
            var shelf = new ShelfService(persist: false);
            var shelfWindow = new ShelfWindow(shelf);
            var shelfHost = HostOffscreen(shelfWindow, 384, 420);
            Pump(400);
            Save((FrameworkElement)shelfHost.Content, Path.Combine(outputDir, "shelf-empty.png"), null);
            var samples = new System.Collections.Specialized.StringCollection();
            foreach (var f in new[] { Environment.ProcessPath, Path.Combine(Environment.SystemDirectory, "notepad.exe"), Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string, AppContext.BaseDirectory })
                if (!string.IsNullOrEmpty(f) && (File.Exists(f) || Directory.Exists(f))) samples.Add(f);
            var sampleData = new System.Windows.DataObject();
            sampleData.SetFileDropList(samples);
            shelf.Add(sampleData);
            Pump(400);
            Save((FrameworkElement)shelfHost.Content, Path.Combine(outputDir, "shelf.png"), null);
            shelfHost.Close();

            // Dock strip: the TaskbarWindow is constructed but never shown, so no AppBar is registered.
            var dock = new TaskbarWindow(vm, new AppBarService(), widgets);
            var dockHost = HostOffscreen(dock, SystemParameters.PrimaryScreenWidth, vm.BarHeightDip);
            Pump(1200);
            Save((FrameworkElement)dockHost.Content, Path.Combine(outputDir, "dock.png"), null);

            // The dock's right-click menu, opened off-screen (a ContextMenu only renders inside its own popup).
            if (dockHost.Content is FrameworkElement dockRoot && dockRoot.ContextMenu is System.Windows.Controls.ContextMenu dockMenu)
            {
                dockMenu.PlacementTarget = dockRoot;
                dockMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Absolute;
                dockMenu.HorizontalOffset = -32000;
                dockMenu.VerticalOffset = -32000;
                dockMenu.IsOpen = true;
                Pump(500);
                Save(dockMenu, Path.Combine(outputDir, "dock-menu.png"), null);
                dockMenu.IsOpen = false;
            }

            // Transparent bar over a stand-in wallpaper (dark → light gradient): the strip's text must stay readable.
            bool wasTransparent = vm.IsBarTransparent;
            vm.IsBarTransparent = true;
            dock.ApplyDockTextPalette();
            foreach (System.Collections.DictionaryEntry kv in dock.Resources) dockHost.Resources[kv.Key] = kv.Value;
            var wall = new LinearGradientBrush(Color.FromRgb(24, 40, 70), Color.FromRgb(230, 200, 150), 0);
            dockHost.Background = wall;
            Pump(600);
            Save((FrameworkElement)dockHost.Content, Path.Combine(outputDir, "dock-transparent.png"), new DrawingImage(new GeometryDrawing(wall, null, new RectangleGeometry(new Rect(0, 0, 1920, 80)))));
            vm.IsBarTransparent = false;
            dock.ApplyDockTextPalette();
            foreach (var k in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextMutedBrush", "StrokeBrush", "StrokeStrongBrush", "PillBackgroundBrush", "PillHoverBrush", "PillActiveBrush", "SurfaceBrush", "SurfaceRaisedBrush", "SurfaceSunkenBrush" })
                if (!dock.Resources.Contains(k)) dockHost.Resources.Remove(k);
            dockHost.Background = null;
            Pump(600);
            Save((FrameworkElement)dockHost.Content, Path.Combine(outputDir, "dock-solid.png"), null);
            vm.IsBarTransparent = wasTransparent;
            dock.ApplyDockTextPalette();
            foreach (var k in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextMutedBrush", "StrokeBrush", "StrokeStrongBrush", "PillBackgroundBrush", "PillHoverBrush", "PillActiveBrush", "SurfaceBrush", "SurfaceRaisedBrush", "SurfaceSunkenBrush" })
                if (!dock.Resources.Contains(k)) dockHost.Resources.Remove(k);
            Pump(300);

            // Drop highlight: first app icon and Downloads as if a file were dragged over them.
            var dropItem = vm.DockStripItems.OfType<DockAppItem>().FirstOrDefault();
            if (dropItem != null) dropItem.IsDropTarget = true;
            if (dock.FindName("DownloadsButton") is FrameworkElement downloads) downloads.Tag = "drop";
            Pump(400);
            Save((FrameworkElement)dockHost.Content, Path.Combine(outputDir, "dock-drop.png"), null);
            if (dropItem != null) dropItem.IsDropTarget = false;

            // Launch bounce: frames 0.14 s apart while an icon is "opening" (the icon must leave its rest position).
            var launchItem = vm.DockStripItems.OfType<DockAppItem>().FirstOrDefault(a => !a.IsOpen) ?? vm.DockStripItems.OfType<DockAppItem>().FirstOrDefault();
            if (launchItem != null)
            {
                var launchLog = new System.Text.StringBuilder();
                bool was = launchItem.IsOpen;
                launchItem.IsOpen = false;
                launchItem.IsLaunching = true;
                for (int f = 0; f < 4; f++)
                {
                    Pump(140);
                    Save((FrameworkElement)dockHost.Content, Path.Combine(outputDir, $"dock-launch-{f}.png"), null);
                    launchLog.AppendLine($"frame {f}: {launchItem.Title} launching={launchItem.IsLaunching} anim={vm.AnimationsEnabled} y={FindLaunchY(dockHost, launchItem)}");
                }
                launchItem.IsLaunching = false;
                launchItem.IsOpen = was;
                File.WriteAllText(Path.Combine(outputDir, "launch-test.txt"), launchLog.ToString());
            }
            RunDropSelfTest(outputDir);
            RunGameModeSelfTest(vm, outputDir);
            RenderFolderStack(outputDir);
            RenderQuickSearch(outputDir);
            RenderGamePerf(outputDir);
            RunAutoThemeSelfTest(outputDir);
            File.WriteAllText(Path.Combine(outputDir, "media-match-test.txt"), string.Join(Environment.NewLine, new[]
            {
                ("TheBrowserCompany.Dia_ttt1ap7aakyb4!Dia", "Dia", true),
                ("Spotify.exe", "Spotify", true),
                ("Chrome", "chrome", true),
                ("MSEdge", "msedge", true),
                ("Chrome", "Discord", false),
                ("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", true),
                ("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Dia", false),
            }.Select(c => $"{c.Item1} ~ {c.Item2}: {MediaIntegrationService.SessionBelongsTo(c.Item1, c.Item2)} (expect {c.Item3})")));
            dockHost.Close();

            vm.Dispose();
            File.WriteAllText(Path.Combine(outputDir, "done.txt"), DateTime.Now.ToString("O"));
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(outputDir, "error.txt"), ex.ToString());
        }
        finally
        {
            Environment.Exit(0);
        }
    }

    /// <summary>
    /// Halftone effect frames (halftone-00..23.png, ~15 fps) and a CPU measurement: process CPU over 5s with the
    /// animation running minus 5s with it hidden, as a share of one core (halftone-cpu.txt).
    /// </summary>
    private static void RenderHalftone(string outputDir, string? source)
    {
        var view = new Controls.HalftoneView { Width = 300, Height = 300, Source = source, CellSize = new WinDock.Models.HalftoneWidgetSettings().CellSize, Ripple = true };
        var host = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Left = -32000, Top = -32000, Width = 300, Height = 300, Content = view,
        };
        Stage(outputDir, "halftone: show");
        host.Show();
        Stage(outputDir, "halftone: shown");
        Pump(1000);
        Stage(outputDir, "halftone: pumped");
        for (int i = 0; i < 24; i++)
        {
            Pump(66);
            Save(view, Path.Combine(outputDir, $"halftone-{i:00}.png"), null);
        }

        var proc = System.Diagnostics.Process.GetCurrentProcess();
        double Measure(int ms)
        {
            proc.Refresh();
            var before = proc.TotalProcessorTime;
            Pump(ms);
            proc.Refresh();
            return (proc.TotalProcessorTime - before).TotalMilliseconds / ms * 100.0;
        }
        Stage(outputDir, "halftone: frames saved");
        double running = Measure(5000);
        Stage(outputDir, "halftone: measured");
        bool animating = view.IsAnimating;
        view.Visibility = Visibility.Collapsed;
        Pump(300);
        double idle = Measure(5000);
        File.WriteAllText(Path.Combine(outputDir, "halftone-cpu.txt"),
            $"animating={animating} running={running:F1}% idle={idle:F1}% halftone≈{running - idle:F1}% of one core (cores={Environment.ProcessorCount})");
        // Music mode: frames at silence / loud (level forced, clock stopped), then the cost of the meter alone.
        view.Visibility = Visibility.Visible;
        view.Ripple = false;
        view.AudioReactive = false;
        Pump(300);
        foreach (var (name, level) in new[] { ("quiet", 0.0), ("loud", 0.9) })
        {
            view.SetAudioLevelForTest(level);
            Pump(200);
            Save(view, Path.Combine(outputDir, $"halftone-audio-{name}.png"), null);
        }
        Stage(outputDir, "halftone: audio frames");
        view.SetAudioLevelForTest(0);
        view.Ascii = true;
        Pump(300);
        Save(view, Path.Combine(outputDir, "halftone-ascii.png"), null);
        view.CellSize = 10;
        Pump(500);
        Save(view, Path.Combine(outputDir, "halftone-ascii-10.png"), null);
        view.Ascii = false;
        view.Source = null; // still image (built-in gradient): with silence nothing should be redrawn
        Pump(500);
        view.AudioReactive = true;
        Pump(300);
        Stage(outputDir, "halftone: before meter");
        float peakNow = WinDock.Services.AudioLevelMeter.Peak();
        Stage(outputDir, "halftone: after meter");
        int framesBefore = view.RenderCount;
        Pump(3000);
        int frames = view.RenderCount - framesBefore;
        File.AppendAllText(Path.Combine(outputDir, "halftone-cpu.txt"),
            $"{Environment.NewLine}music mode, still image, 3 s: frames drawn={frames} (system peak={peakNow:F4}, max={view.MaxPeakSeen:F4}; expect 0 in silence, ~60 with sound)");
        host.Close();
    }

    /// <summary>Moves a window's content (with its resources and inherited text settings) into an off-screen host.</summary>
    /// <summary>
    /// Files dropped on dock icons, exercised by code (no real mouse): classification of app/folder targets and a
    /// real move and Ctrl-copy into a temp folder. Results in drop-test.txt.
    /// </summary>
    private static void RunDropSelfTest(string outputDir)
    {
        var log = new System.Text.StringBuilder();
        string root = Path.Combine(Path.GetTempPath(), "windock-drop-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string src = Directory.CreateDirectory(Path.Combine(root, "src")).FullName;
            string dst = Directory.CreateDirectory(Path.Combine(root, "dst")).FullName;
            string a = Path.Combine(src, "a.txt"), b = Path.Combine(src, "b.txt");
            File.WriteAllText(a, "a"); File.WriteAllText(b, "b");

            string notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            log.AppendLine($"classify notepad.exe = {DockDropService.Classify(notepad)} (expect OpenWith)");
            log.AppendLine($"classify explorer.exe = {DockDropService.Classify(explorer)} (expect None)");
            log.AppendLine($"classify folder = {DockDropService.Classify(dst)} (expect IntoFolder)");
            log.AppendLine($"classify Downloads = {DockDropService.Classify(DockDropService.DownloadsFolder)} (expect IntoFolder)");

            DockDropService.Execute(dst, new[] { a }, copy: false);
            log.AppendLine($"move: src a exists={File.Exists(a)} (expect False), dst a exists={File.Exists(Path.Combine(dst, "a.txt"))} (expect True)");
            DockDropService.Execute(dst, new[] { b }, copy: true);
            log.AppendLine($"copy: src b exists={File.Exists(b)} (expect True), dst b exists={File.Exists(Path.Combine(dst, "b.txt"))} (expect True)");
        }
        catch (Exception ex) { log.AppendLine("ERROR " + ex); }
        finally { try { Directory.Delete(root, true); } catch { } }
        File.WriteAllText(Path.Combine(outputDir, "drop-test.txt"), log.ToString());
    }

    /// <summary>Game mode by code: simulates a fullscreen app and checks that telemetry stops and comes back.</summary>
    private static void RunGameModeSelfTest(MainViewModel vm, string outputDir)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            var fullscreen = typeof(MainViewModel).GetProperty(nameof(MainViewModel.IsFullscreenActive))!;
            var timerField = typeof(MainViewModel).GetField("_telemetryTimer", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            bool TimerOn() => ((DispatcherTimer)timerField.GetValue(vm)!).IsEnabled;
            bool saved = vm.AutoGameMode;

            vm.AutoGameMode = true;
            fullscreen.SetValue(vm, true);
            log.AppendLine($"fullscreen+auto: gameMode={vm.IsGameModeActive} (expect True) telemetry={TimerOn()} (expect False)");
            fullscreen.SetValue(vm, false);
            log.AppendLine($"exit fullscreen: gameMode={vm.IsGameModeActive} (expect False) telemetry={TimerOn()} (expect True)");
            vm.AutoGameMode = false;
            fullscreen.SetValue(vm, true);
            log.AppendLine($"fullscreen, option off: gameMode={vm.IsGameModeActive} (expect False) telemetry={TimerOn()} (expect True)");
            fullscreen.SetValue(vm, false);
            vm.AutoGameMode = saved;
        }
        catch (Exception ex) { log.AppendLine("ERROR " + ex); }
        File.WriteAllText(Path.Combine(outputDir, "game-mode-test.txt"), log.ToString());
    }

    /// <summary>Folder stack over a temp folder of sample files (not the user's Downloads): stack.png + ordering check.</summary>
    private static void RenderFolderStack(string outputDir)
    {
        string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "windock-stack-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        var log = new System.Text.StringBuilder();
        try
        {
            string[] names = { "relatorio.pdf", "foto.png", "planilha.xlsx", "notas.txt", "instalador.exe", "musica.mp3", "video.mp4" };
            for (int i = 0; i < names.Length; i++)
            {
                string f = Path.Combine(root, names[i]);
                File.WriteAllText(f, "x");
                File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddMinutes(-i)); // first name = newest
            }
            Directory.CreateDirectory(Path.Combine(root, "projeto"));
            Directory.SetLastWriteTimeUtc(Path.Combine(root, "projeto"), DateTime.UtcNow.AddHours(-1));
            File.WriteAllText(Path.Combine(root, "desktop.ini"), "x");
            File.SetAttributes(Path.Combine(root, "desktop.ini"), FileAttributes.Hidden | FileAttributes.System);

            var entries = FolderStackWindow.RecentEntries(root);
            log.AppendLine($"count={entries.Count} (expect 8, hidden skipped)");
            log.AppendLine($"first={entries.FirstOrDefault()?.Name} (expect relatorio.pdf) last={entries.LastOrDefault()?.Name} (expect projeto)");

            var stack = new FolderStackWindow();
            var host = HostOffscreen(stack, 432, 420);
            var items = stack.FindName("ItemsList") as System.Windows.Controls.ItemsControl;
            if (items != null) items.ItemsSource = entries;
            if (stack.FindName("FolderTitle") is System.Windows.Controls.TextBlock title) title.Text = "Downloads";
            if (stack.FindName("EmptyHint") is UIElement hint) hint.Visibility = Visibility.Collapsed;
            if (stack.FindName("CountText") is System.Windows.Controls.TextBlock count) count.Text = $"{entries.Count} itens";
            Pump(500);
            Save((FrameworkElement)host.Content, Path.Combine(outputDir, "stack.png"), null);
            host.Close();
        }
        catch (Exception ex) { log.AppendLine("ERROR " + ex); }
        finally { try { Directory.Delete(root, true); } catch { } }
        File.WriteAllText(Path.Combine(outputDir, "stack-test.txt"), log.ToString());
    }

    /// <summary>In-game performance panel with live metrics (main GPU read through D3DKMT/DXGI) + the values in a txt.</summary>
    private static void RenderGamePerf(string outputDir)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            var hw = new HardwareMonitorService();
            Pump(600);
            System.Threading.Thread.Sleep(3000); // first GPU sample runs in the background
            var m = hw.GetCurrentMetrics();
            System.Threading.Thread.Sleep(600);
            m = hw.GetCurrentMetrics();
            log.AppendLine($"gpu={m.GpuName} use={m.GpuPercent}% temp={m.GpuTemperatureC}C vram={m.VramUsedGb}/{m.VramTotalGb} GB cpu={m.CpuPercent}%");
            var overlay = new GamePerfOverlayWindow(hw);
            overlay.SetMetrics(m);
            var host = HostOffscreen(overlay, 460, 28);
            Pump(300);
            Save((FrameworkElement)host.Content, Path.Combine(outputDir, "game-perf.png"), null);
            host.Close();
        }
        catch (Exception ex) { log.AppendLine("ERROR " + ex); }
        File.WriteAllText(Path.Combine(outputDir, "game-perf-test.txt"), log.ToString());
    }

    /// <summary>Quick search bar: empty (recent files) and with a query (real apps index, read-only) + ranking checks.</summary>
    private static void RenderQuickSearch(string outputDir)
    {
        var log = new System.Text.StringBuilder();
        try
        {
            var service = new QuickSearchService();
            service.LoadAppsNow();
            log.AppendLine($"apps={service.AppCount} (expect > 0)");
            var recent = QuickSearchService.LoadRecent();
            log.AppendLine($"recent={recent.Count}");
            log.AppendLine($"accent-less 'tema automatico' -> {service.Search("tema automatico", recent).FirstOrDefault()?.Title} (expect Tema automático)");
            log.AppendLine($"'bloco' -> {service.Search("bloco", recent).FirstOrDefault()?.Title}");
            log.AppendLine($"'xyzqwk' -> {service.Search("xyzqwk", recent).Count} (expect 0)");

            var window = new QuickSearchWindow(service);
            var host = HostOffscreen(window, 632, 640);
            window.ShortcutText = "Alt+Espaço";
            window.Preview(string.Empty, recent);
            Pump(400);
            Save((FrameworkElement)host.Content, Path.Combine(outputDir, "quicksearch-empty.png"), null);
            window.Preview("tem", recent);
            Pump(600);
            Save((FrameworkElement)host.Content, Path.Combine(outputDir, "quicksearch.png"), null);
            host.Close();
        }
        catch (Exception ex) { log.AppendLine("ERROR " + ex); }
        File.WriteAllText(Path.Combine(outputDir, "quicksearch-test.txt"), log.ToString());
    }

    /// <summary>Wallpaper accent from generated images (no user files): vivid → its hue, gray → none.</summary>
    private static void RunAutoThemeSelfTest(string outputDir)
    {
        var log = new System.Text.StringBuilder();
        string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "windock-theme-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        try
        {
            string Make(string name, Color main, Color rest)
            {
                var v = new DrawingVisual();
                using (var g = v.RenderOpen())
                {
                    g.DrawRectangle(new SolidColorBrush(rest), null, new Rect(0, 0, 200, 100));
                    g.DrawRectangle(new SolidColorBrush(main), null, new Rect(0, 0, 80, 100));
                }
                var rtb = new RenderTargetBitmap(200, 100, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(v);
                string f = Path.Combine(dir, name + ".png");
                using var fs = File.Create(f);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                enc.Save(fs);
                return f;
            }
            var orange = WallpaperAccent.FromImage(Make("orange", Color.FromRgb(230, 110, 20), Color.FromRgb(30, 30, 34)));
            var teal = WallpaperAccent.FromImage(Make("teal", Color.FromRgb(10, 90, 100), Color.FromRgb(240, 240, 240)));
            var gray = WallpaperAccent.FromImage(Make("gray", Color.FromRgb(120, 120, 120), Color.FromRgb(20, 20, 20)));
            log.AppendLine($"orange wallpaper -> {orange} (expect an orange)");
            log.AppendLine($"dark teal wallpaper -> {teal} (expect a lighter teal)");
            log.AppendLine($"gray wallpaper -> {(gray?.ToString() ?? "none")} (expect none)");
            var current = WallpaperAccent.CurrentWallpaperPath();
            log.AppendLine($"Windows wallpaper -> {(current == null ? "no file" : WallpaperAccent.FromImage(current)?.ToString() ?? "none")}");
            var we = WallpaperAccent.WallpaperEngineImage(0);
            log.AppendLine($"Wallpaper Engine config -> {WallpaperAccent.WallpaperEngineConfig() ?? "not running"}");
            log.AppendLine($"Wallpaper Engine image -> {we ?? "none"} -> {(we == null ? "-" : WallpaperAccent.FromImage(we)?.ToString() ?? "none")}");
            log.AppendLine($"active (used by the dock) -> {WallpaperAccent.ActiveWallpaperImage()}");
        }
        catch (Exception ex) { log.AppendLine("ERROR " + ex); }
        finally { try { Directory.Delete(dir, true); } catch { } }
        File.WriteAllText(Path.Combine(outputDir, "auto-theme-test.txt"), log.ToString());
    }

    /// <summary>Y offset of the bouncing icon grid (26x26) of a dock item, or NaN if not found.</summary>
    private static double FindLaunchY(DependencyObject root, object item)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is Grid g && g.Width == 26 && g.DataContext == item && g.RenderTransform is TranslateTransform t) return t.Y;
            double r = FindLaunchY(c, item);
            if (!double.IsNaN(r)) return r;
        }
        return double.NaN;
    }

    /// <summary>Progress marker (progress.txt), to see where a stuck run stopped.</summary>
    private static void Stage(string outputDir, string what) =>
        File.AppendAllText(Path.Combine(outputDir, "progress.txt"), $"{DateTime.Now:HH:mm:ss.fff} {what}{Environment.NewLine}");

    private static Window HostOffscreen(Window source, double width, double height)
    {
        var content = (FrameworkElement)source.Content;
        source.Content = null;

        var host = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Topmost = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -32000,
            Top = -32000,
            Width = width,
            Height = height,
            Background = source.Background,
            FontFamily = source.FontFamily,
            DataContext = source.DataContext,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true
        };
        host.Resources.MergedDictionaries.Add(source.Resources);
        TextOptions.SetTextFormattingMode(host, TextOptions.GetTextFormattingMode(source));
        TextOptions.SetTextRenderingMode(host, TextOptions.GetTextRenderingMode(source));
        TextOptions.SetTextHintingMode(host, TextOptions.GetTextHintingMode(source));
        host.Content = content;

        // Keep x:Name lookups (FindName) working against the original window's name scope.
        NameScope.SetNameScope(host, NameScope.GetNameScope(source));
        host.Show();
        return host;
    }

    private static void Save(FrameworkElement element, string path, ImageSource? background)
    {
        int w = (int)Math.Ceiling(element.ActualWidth);
        int h = (int)Math.Ceiling(element.ActualHeight);
        if (w <= 0 || h <= 0) return;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (background != null)
            {
                dc.DrawImage(background, new Rect(0, 0, w, h));
            }
            else if (Window.GetWindow(element)?.Background is Brush windowBackground)
            {
                // The window's own background is not part of the content visual: paint it like the real window does.
                dc.DrawRectangle(windowBackground, null, new Rect(0, 0, w, h));
            }
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, w, h));
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    /// <summary>Every icon of the pack at 16 and 24 DIPs with its name: parse check and visual reference.</summary>
    private static void RenderIconSheet(string path)
    {
        var names = Controls.LucideIcons.PathData.Keys.OrderBy(k => k).ToList();
        var panel = new WrapPanel { Width = 1200, Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)) };
        var bad = new System.Collections.Generic.List<string>();
        foreach (string name in names)
        {
            if (Controls.Icon.GetGeometry(name) == null || Controls.Icon.GetGeometry(name)!.Bounds.IsEmpty) bad.Add(name);
            var cell = new StackPanel { Width = 100, Margin = new Thickness(0, 8, 0, 8) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(new Controls.Icon { Kind = name, Size = 16, Foreground = Brushes.Gainsboro, Margin = new Thickness(0, 4, 10, 0) });
            row.Children.Add(new Controls.Icon { Kind = name, Size = 24, Foreground = Brushes.Gainsboro });
            cell.Children.Add(row);
            cell.Children.Add(new TextBlock { Text = name, FontSize = 9, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            panel.Children.Add(cell);
        }
        panel.Measure(new Size(1200, double.PositiveInfinity));
        panel.Arrange(new Rect(panel.DesiredSize));
        panel.UpdateLayout();
        var rtb = new RenderTargetBitmap((int)panel.ActualWidth, (int)panel.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(panel);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(path)) encoder.Save(fs);
        File.WriteAllText(Path.ChangeExtension(path, ".txt"), $"{names.Count} icons, invalid: {string.Join(", ", bad)}");
    }

    private static ImageSource? LoadWallpaper()
    {
        try
        {
            string? path = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Windows\Themes\TranscodedWallpaper");
            }
            if (!File.Exists(path)) return null;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        // Normal priority: above the halftone's Render-priority frame timer, so a busy animation cannot starve the wait.
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
