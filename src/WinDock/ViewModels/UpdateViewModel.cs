using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using WinDock.Services;

namespace WinDock.ViewModels;

/// <summary>
/// "Atualizações" in the settings: checks the GitHub releases at startup and every 12 hours (when the option is on and
/// no fullscreen app is in front), shows the state, and installs a newer release on request.
/// </summary>
public sealed class UpdateViewModel : INotifyPropertyChanged
{
    private readonly UpdateService _service = new();
    private readonly Func<bool> _autoCheckEnabled;
    private readonly Func<bool> _isBusyWithFullscreen;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(12) };
    private UpdateRelease? _latest;
    private bool _busy;
    private string _status = "Ainda não verificado";

    public UpdateViewModel(Func<bool> autoCheckEnabled, Func<bool> isBusyWithFullscreen)
    {
        _autoCheckEnabled = autoCheckEnabled;
        _isBusyWithFullscreen = isBusyWithFullscreen;
        CheckCommand = new RelayCommand(() => _ = CheckAsync(manual: true), () => !_busy);
        InstallCommand = new RelayCommand(() => _ = InstallAsync(), () => !_busy && IsUpdateAvailable && CanInstall);
        OpenReleasePageCommand = new RelayCommand(OpenReleasePage);
        _timer.Tick += (_, _) => { if (_autoCheckEnabled() && !_isBusyWithFullscreen()) _ = CheckAsync(manual: false); };
    }

    /// <summary>Raised after the new files are staged: the app must exit so the update script can copy them.</summary>
    public event Action? RestartRequested;
    public event PropertyChangedEventHandler? PropertyChanged;

    public ICommand CheckCommand { get; }
    public ICommand InstallCommand { get; }
    public ICommand OpenReleasePageCommand { get; }

    public string CurrentVersionText => "Versão " + UpdateService.CurrentVersion.ToString(3);
    public bool CanInstall => !UpdateService.IsDevelopmentBuild;
    public bool IsUpdateAvailable => UpdateService.IsNewer(_latest);
    public string InstallText => _latest != null ? $"Atualizar para {_latest.Version.ToString(3)}" : "Atualizar";

    public string StatusText
    {
        get => _status;
        private set { _status = value; OnPropertyChanged(); }
    }

    /// <summary>First automatic check, a little after startup so it never competes with the dock coming up.</summary>
    public void Start()
    {
        _timer.Start();
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        first.Tick += (_, _) =>
        {
            first.Stop();
            if (_autoCheckEnabled() && !_isBusyWithFullscreen()) _ = CheckAsync(manual: false);
        };
        first.Start();
    }

    public async Task CheckAsync(bool manual)
    {
        if (_busy) return;
        SetBusy(true);
        if (manual) StatusText = "Procurando…";
        try
        {
            _latest = await _service.GetLatestAsync();
            StatusText = _latest == null ? "Nenhuma versão publicada ainda"
                : IsUpdateAvailable ? $"Versão {_latest.Version.ToString(3)} disponível" + (CanInstall ? "" : " (cópia de desenvolvimento: atualize pelo código)")
                : "Você está na versão mais recente";
        }
        catch (Exception ex)
        {
            Debug.WriteLine("[Update] check failed: " + ex.Message);
            if (manual) StatusText = "Não foi possível verificar agora";
        }
        finally
        {
            SetBusy(false);
            OnPropertyChanged(nameof(IsUpdateAvailable));
            OnPropertyChanged(nameof(InstallText));
        }
    }

    private async Task InstallAsync()
    {
        if (_latest == null || !CanInstall) return;
        SetBusy(true);
        try
        {
            await _service.PrepareInstallAsync(_latest, new Progress<string>(s => StatusText = s));
            StatusText = "Reiniciando…";
            RestartRequested?.Invoke();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("[Update] install failed: " + ex);
            StatusText = "A atualização falhou: " + ex.Message;
            SetBusy(false);
        }
    }

    private void OpenReleasePage()
    {
        string url = _latest?.PageUrl is { Length: > 0 } page ? page : $"https://github.com/{UpdateService.Repo}/releases";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        CommandManager.InvalidateRequerySuggested();
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
