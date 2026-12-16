using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using WinDock.Models;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace WinDock.ViewModels;

/// <summary>
/// State of the decorative halftone widget. Persisted in <see cref="DockSettings.Halftone"/>; every change calls
/// <c>save</c> (MainViewModel.SaveAllCustomizationsToDisk).
/// </summary>
public sealed class HalftoneWidgetViewModel : INotifyPropertyChanged
{
    private readonly Action _save;
    private HalftoneWidgetSettings _s = new();

    public HalftoneWidgetViewModel(Action save)
    {
        _save = save;
        PickSourceCommand = new RelayCommand(PickSource);
        ClearSourceCommand = new RelayCommand(() => SourcePath = null);
        ToggleShapeCommand = new RelayCommand(() => RoundDots = !RoundDots);
        ToggleInvertCommand = new RelayCommand(() => Invert = !Invert);
        ToggleRippleCommand = new RelayCommand(() => Ripple = !Ripple);
        ToggleAudioCommand = new RelayCommand(() => AudioReactive = !AudioReactive);
        ToggleAsciiCommand = new RelayCommand(() => Ascii = !Ascii);
        UseThemeColorsCommand = new RelayCommand(() => { DotColorHex = null; BackgroundColorHex = null; });
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ICommand PickSourceCommand { get; }
    public ICommand ClearSourceCommand { get; }
    public ICommand ToggleShapeCommand { get; }
    public ICommand ToggleInvertCommand { get; }
    public ICommand ToggleRippleCommand { get; }
    public ICommand ToggleAudioCommand { get; }
    public ICommand ToggleAsciiCommand { get; }
    public ICommand UseThemeColorsCommand { get; }

    public void Load(HalftoneWidgetSettings? settings)
    {
        _s = settings ?? new HalftoneWidgetSettings();
        OnPropertyChanged(string.Empty);
    }

    public HalftoneWidgetSettings Snapshot() => _s;

    public bool IsVisible { get => _s.IsVisible; set => Set(_s.IsVisible, value, v => _s.IsVisible = v); }
    public double X { get => _s.X; set => Set(_s.X, value, v => _s.X = v); }
    public double Y { get => _s.Y; set => Set(_s.Y, value, v => _s.Y = v); }
    public double Width { get => _s.Width; set => Set(_s.Width, Math.Clamp(value, 180, 520), v => _s.Width = v); }

    public string? SourcePath
    {
        get => _s.SourcePath;
        set { if (Set(_s.SourcePath, value, v => _s.SourcePath = v)) OnPropertyChanged(nameof(SourceName)); }
    }

    public string SourceName => string.IsNullOrEmpty(SourcePath) ? "Padrão (gradiente)" : Path.GetFileName(SourcePath);

    /// <summary>Null = theme accent.</summary>
    public string? DotColorHex
    {
        get => _s.DotColorHex;
        set { if (Set(_s.DotColorHex, Normalize(value), v => _s.DotColorHex = v)) OnPropertyChanged(nameof(UsesThemeColors)); }
    }

    /// <summary>Null = theme surface.</summary>
    public string? BackgroundColorHex
    {
        get => _s.BackgroundColorHex;
        set { if (Set(_s.BackgroundColorHex, Normalize(value), v => _s.BackgroundColorHex = v)) OnPropertyChanged(nameof(UsesThemeColors)); }
    }

    public bool UsesThemeColors => DotColorHex == null && BackgroundColorHex == null;

    public double CellSize { get => _s.CellSize; set => Set(_s.CellSize, Math.Clamp(Math.Round(value), 4, 20), v => _s.CellSize = v); }
    public bool RoundDots { get => _s.RoundDots; set => Set(_s.RoundDots, value, v => _s.RoundDots = v); }
    public bool Invert { get => _s.Invert; set => Set(_s.Invert, value, v => _s.Invert = v); }
    public double Speed { get => _s.Speed; set => Set(_s.Speed, Math.Clamp(Math.Round(value, 2), 0.25, 3), v => _s.Speed = v); }
    public bool Ripple { get => _s.Ripple; set => Set(_s.Ripple, value, v => _s.Ripple = v); }
    public bool AudioReactive { get => _s.AudioReactive; set => Set(_s.AudioReactive, value, v => _s.AudioReactive = v); }
    public bool Ascii { get => _s.Ascii; set => Set(_s.Ascii, value, v => _s.Ascii = v); }
    public double Contrast { get => _s.Contrast; set => Set(_s.Contrast, Math.Clamp(Math.Round(value, 2), 0, 1), v => _s.Contrast = v); }
    public double Detail { get => _s.Detail; set => Set(_s.Detail, Math.Clamp(Math.Round(value, 2), 0, 1), v => _s.Detail = v); }

    private void PickSource()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolher imagem, GIF ou vídeo para o meio-tom",
            Filter = "Imagens, GIFs e vídeos|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.mp4;*.wmv;*.mov|Todos os arquivos|*.*",
        };
        if (dialog.ShowDialog() == true) SourcePath = dialog.FileName;
    }

    private static string? Normalize(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        hex = hex.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        try { System.Windows.Media.ColorConverter.ConvertFromString(hex); return hex.ToUpperInvariant(); }
        catch { return null; }
    }

    private bool Set<T>(T current, T value, Action<T> apply, [CallerMemberName] string? name = null)
    {
        if (Equals(current, value)) return false;
        apply(value);
        OnPropertyChanged(name);
        if (!App.IsSnapshotMode) _save();
        return true;
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
