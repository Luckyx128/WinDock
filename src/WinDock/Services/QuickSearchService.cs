using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media;
using WinDock.Interop;

namespace WinDock.Services;

public enum QuickSearchKind { App, Recent, Setting }

/// <summary>One result of the quick search bar: an app, a recent file or a page of the settings.</summary>
public sealed class QuickSearchResult
{
    public required string Title { get; init; }
    public required QuickSearchKind Kind { get; init; }
    /// <summary>App: AppsFolder parsing name (AUMID or path). Recent: the .lnk in the Recent folder.</summary>
    public string Target { get; init; } = string.Empty;
    /// <summary>Settings: tab of the settings window.</summary>
    public int SettingsTab { get; init; }
    public string Keywords { get; init; } = string.Empty;
    public DateTime When { get; init; }

    public string KindLabel => Kind switch
    {
        QuickSearchKind.App => "App",
        QuickSearchKind.Recent => "Recente",
        _ => "Configurações",
    };

    public string Subtitle { get; init; } = string.Empty;

    /// <summary>Lucide icon for entries without a real icon (settings).</summary>
    public string IconKind => Kind == QuickSearchKind.Setting ? "settings" : "app-window";
    public bool HasImage => Kind != QuickSearchKind.Setting;

    private ImageSource? _icon;
    private bool _iconLoaded;
    public ImageSource? Icon
    {
        get
        {
            if (_iconLoaded) return _icon;
            _iconLoaded = true;
            try
            {
                _icon = Kind switch
                {
                    QuickSearchKind.App => PackagedAppInterop.LoadAppsFolderIcon(Target, 32),
                    QuickSearchKind.Recent => Win32Interop.ExtractShellIcon(Target, true),
                    _ => null,
                };
            }
            catch { }
            return _icon;
        }
    }

    private string? _normalized, _normalizedKeywords;
    internal string Normalized => _normalized ??= QuickSearchService.Normalize(Title);
    internal string NormalizedKeywords => _normalizedKeywords ??= QuickSearchService.Normalize(Keywords);
}

/// <summary>
/// Index of the quick search bar: the Start menu apps (shell:AppsFolder, packaged apps included), the files in the
/// Windows "Recent" folder and the settings pages. Read-only; the app list is cached and refreshed in the background.
/// </summary>
public sealed class QuickSearchService
{
    public const int MaxResults = 9;

    private static readonly (string Title, int Tab, string Keywords)[] SettingsEntries =
    {
        ("Widgets da dock", 0, "barra relogio midia cpu ram gpu steam discord"),
        ("Widgets na área de trabalho", 1, "desktop papel de parede"),
        ("Modo de edição dos widgets", 1, "mover arrastar grade"),
        ("Largura dos widgets", 1, "tamanho"),
        ("Telemetria de hardware", 1, "cpu ram gpu temperatura"),
        ("Mídia e YouTube", 1, "musica spotify player"),
        ("Vitrine Steam", 1, "jogos games"),
        ("Discord", 1, "voz chat"),
        ("Resumo de IA", 1, "claude openai gemini uso"),
        ("Calendário", 1, "data agenda"),
        ("Clima e temperatura", 1, "tempo previsao"),
        ("Meio-tom animado", 1, "halftone ascii imagem decorativo"),
        ("Foco e Pomodoro", 1, "timer cronometro"),
        ("Ordem da dock", 2, "apps reordenar fixar"),
        ("Atalhos salvos", 2, "apps programas"),
        ("Adicionar atalho", 2, "app programa exe"),
        ("Aparência da barra", 3, "barra transparente fundo"),
        ("Temas", 3, "cores grafite claro escuro"),
        ("Tema automático", 3, "dia noite"),
        ("Destaque do papel de parede", 3, "cor wallpaper"),
        ("Tema da noite", 3, "escuro horario"),
        ("Cor de destaque", 3, "accent"),
        ("Dock no topo da tela", 4, "posicao cima"),
        ("Esconder a barra do Windows", 4, "taskbar nativa"),
        ("Botão Iniciar", 4, "start menu"),
        ("Atalhos do sistema", 4, "bateria rede som wifi volume"),
        ("Lixeira na dock", 4, "reciclagem"),
        ("Pasta Downloads na dock", 4, "pilha"),
        ("Prateleira na dock", 4, "shelf arrastar"),
        ("Modo jogo automático", 4, "tela cheia game"),
        ("Busca rápida", 4, "atalho alt espaco pesquisa"),
        ("Hora na barra", 4, "relogio horario data bandeja"),
        ("Desempenho em jogo", 4, "fps gpu temperatura vram overlay"),
    };

    private readonly List<QuickSearchResult> _settings;
    private volatile List<QuickSearchResult> _apps = new();
    private DateTime _appsLoadedUtc = DateTime.MinValue;
    private int _loadingApps;

    public QuickSearchService()
    {
        _settings = SettingsEntries.Select(s => Prepare(new QuickSearchResult
        {
            Title = s.Title, Kind = QuickSearchKind.Setting, SettingsTab = s.Tab, Keywords = s.Keywords,
            Subtitle = "Configurações do WinDock",
        })).ToList();
    }

    /// <summary>Raised (on a background thread) when the app list finished loading.</summary>
    public event Action? AppsLoaded;

    public int AppCount => _apps.Count;

    /// <summary>Loads (or refreshes, after 10 minutes) the app list on a background STA thread.</summary>
    public void RefreshAppsIfStale()
    {
        if (DateTime.UtcNow - _appsLoadedUtc < TimeSpan.FromMinutes(10)) return;
        if (Interlocked.Exchange(ref _loadingApps, 1) == 1) return;
        var t = new Thread(() =>
        {
            try
            {
                var apps = LoadApps();
                if (apps.Count > 0) { _apps = apps; _appsLoadedUtc = DateTime.UtcNow; }
                AppsLoaded?.Invoke();
            }
            catch (Exception ex) { Debug.WriteLine("[QuickSearch] apps: " + ex.Message); }
            finally { Interlocked.Exchange(ref _loadingApps, 0); }
        }) { IsBackground = true, Name = "QuickSearchApps" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>Blocking load, for the snapshot mode.</summary>
    public void LoadAppsNow()
    {
        var t = new Thread(() => { try { _apps = LoadApps(); _appsLoadedUtc = DateTime.UtcNow; } catch { } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join(15000);
    }

    private static List<QuickSearchResult> LoadApps()
    {
        var list = new List<QuickSearchResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Type? shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType == null) return list;
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic? folder = shell.NameSpace("shell:AppsFolder");
            if (folder == null) return list;
            foreach (dynamic item in folder.Items())
            {
                string name = item.Name ?? string.Empty;
                string path = item.Path ?? string.Empty;
                if (name.Length == 0 || path.Length == 0) continue;
                if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".chm", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) continue;
                string lower = name.ToLowerInvariant();
                if (lower.Contains("uninstall") || lower.Contains("desinstalar")) continue;
                if (!seen.Add(name)) continue;
                list.Add(Prepare(new QuickSearchResult { Title = name, Kind = QuickSearchKind.App, Target = path, Subtitle = "Aplicativo" }));
            }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        return list;
    }

    /// <summary>Most recent files of the Windows "Recent" folder (shortcuts), newest first.</summary>
    public static List<QuickSearchResult> LoadRecent(int max = 200)
    {
        try
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<QuickSearchResult>();
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                // Windows also records app protocol launches here ("ms-gamebar--…", "ms-screenclip…"), and numbers
                // repeated names ("Downloads (10)"): skip the first, keep the newest of the second.
                string title = DuplicateSuffix.Replace(Path.GetFileNameWithoutExtension(f.Name), string.Empty);
                if (title.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) || title.Contains('%') || title.Contains("--")) continue;
                if (!seen.Add(title)) continue;
                list.Add(Prepare(new QuickSearchResult
                {
                    Title = title, Kind = QuickSearchKind.Recent, Target = f.FullName,
                    When = f.LastWriteTime, Subtitle = "Aberto " + Ago(f.LastWriteTime),
                }));
                if (list.Count >= max) break;
            }
            return list;
        }
        catch { return new List<QuickSearchResult>(); }
    }

    private static readonly System.Text.RegularExpressions.Regex DuplicateSuffix = new(@" \(\d+\)$");

    private static string Ago(DateTime when)
    {
        var d = DateTime.Now - when;
        if (d.TotalMinutes < 1) return "agora";
        if (d.TotalHours < 1) return $"há {(int)d.TotalMinutes} min";
        if (d.TotalDays < 1) return $"há {(int)d.TotalHours} h";
        if (d.TotalDays < 2) return "ontem";
        return when.ToString("dd/MM", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Ranked results for <paramref name="query"/>: apps, then settings, then recent files at equal score.
    /// An empty query lists the latest recent files.
    /// </summary>
    public List<QuickSearchResult> Search(string query, IReadOnlyList<QuickSearchResult> recent)
    {
        string q = Normalize(query);
        if (q.Length == 0) return recent.Take(MaxResults).ToList();

        var scored = new List<(QuickSearchResult R, int S)>();
        void Add(IEnumerable<QuickSearchResult> items, int bonus)
        {
            foreach (var r in items)
            {
                int s = Score(r, q);
                if (s > 0) scored.Add((r, s + bonus));
            }
        }
        Add(_apps, 3);
        Add(_settings, 2);
        Add(recent, 0);
        return scored.OrderByDescending(x => x.S).ThenBy(x => x.R.Title.Length).Select(x => x.R).Take(MaxResults).ToList();
    }

    /// <summary>Prefix of the title &gt; prefix of a word &gt; inside the title &gt; initials &gt; keyword.</summary>
    internal static int Score(QuickSearchResult r, string q)
    {
        string t = r.Normalized;
        if (t == q) return 100;
        if (t.StartsWith(q, StringComparison.Ordinal)) return 80;
        int i = t.IndexOf(q, StringComparison.Ordinal);
        if (i > 0 && !char.IsLetterOrDigit(t[i - 1])) return 65;
        if (i > 0) return 45;
        if (q.Length >= 2 && Initials(t).StartsWith(q, StringComparison.Ordinal)) return 40;
        if (q.Length >= 3 && r.NormalizedKeywords.Contains(q, StringComparison.Ordinal)) return 25;
        return 0;
    }

    private static string Initials(string t) =>
        new(t.Split(new[] { ' ', '-', '_', '.', '&' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]).ToArray());

    /// <summary>Normalizes the text once up front, so the first search does not pay for it.</summary>
    private static QuickSearchResult Prepare(QuickSearchResult r)
    {
        _ = r.Normalized;
        _ = r.NormalizedKeywords;
        return r;
    }

    /// <summary>Lower case without accents, so "configuracoes" finds "Configurações".</summary>
    public static string Normalize(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Opens an app or a recent file. Settings are opened by the caller.</summary>
    public static void Launch(QuickSearchResult r)
    {
        try
        {
            switch (r.Kind)
            {
                case QuickSearchKind.App:
                    Process.Start(new ProcessStartInfo("explorer.exe", PackagedAppInterop.AppsFolderPrefix + r.Target) { UseShellExecute = true });
                    break;
                case QuickSearchKind.Recent:
                    Process.Start(new ProcessStartInfo(r.Target) { UseShellExecute = true });
                    break;
            }
        }
        catch (Exception ex) { Debug.WriteLine("[QuickSearch] launch failed: " + ex.Message); }
    }
}
