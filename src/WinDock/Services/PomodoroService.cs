using System;
using System.Media;
using System.Threading;
using WinDock.Models;

namespace WinDock.Services;

public sealed class PomodoroService : IPomodoroService, IDisposable
{
    private readonly object _syncLock = new();
    private readonly System.Threading.Timer _timer;

    private PomodoroMode _mode = PomodoroMode.Focus;
    private PomodoroState _state = PomodoroState.Stopped;
    private TimeSpan _focusDuration = TimeSpan.FromMinutes(25);
    private TimeSpan _shortBreakDuration = TimeSpan.FromMinutes(5);
    private TimeSpan _longBreakDuration = TimeSpan.FromMinutes(15);
    private TimeSpan _remainingTime;
    private TimeSpan _currentTotalDuration;
    private int _completedSessions = 0;
    private bool _disposed;

    public event EventHandler<PomodoroStatus>? StatusChanged;

    public PomodoroService()
    {
        _currentTotalDuration = _focusDuration;
        _remainingTime = _focusDuration;
        _timer = new System.Threading.Timer(OnTick, null, Timeout.Infinite, Timeout.Infinite);
    }

    public PomodoroStatus GetStatus()
    {
        lock (_syncLock)
        {
            return BuildStatusUnchecked();
        }
    }

    public void Start()
    {
        lock (_syncLock)
        {
            if (_disposed || _state == PomodoroState.Running) return;

            if (_remainingTime <= TimeSpan.Zero)
            {
                _remainingTime = _currentTotalDuration;
            }

            _state = PomodoroState.Running;
            _timer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            RaiseStatusChanged();
        }
    }

    public void Pause()
    {
        lock (_syncLock)
        {
            if (_disposed || _state != PomodoroState.Running) return;

            _state = PomodoroState.Paused;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            RaiseStatusChanged();
        }
    }

    public void ToggleStartPause()
    {
        lock (_syncLock)
        {
            if (_state == PomodoroState.Running)
            {
                Pause();
            }
            else
            {
                Start();
            }
        }
    }

    public void Reset()
    {
        lock (_syncLock)
        {
            if (_disposed) return;

            _state = PomodoroState.Stopped;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _remainingTime = _currentTotalDuration;
            RaiseStatusChanged();
        }
    }

    public void SkipToNext()
    {
        lock (_syncLock)
        {
            if (_disposed) return;

            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            AdvanceToNextSession(playNotification: false);
        }
    }

    public void SetMode(PomodoroMode mode)
    {
        lock (_syncLock)
        {
            if (_disposed) return;

            _mode = mode;
            _currentTotalDuration = mode switch
            {
                PomodoroMode.Focus => _focusDuration,
                PomodoroMode.ShortBreak => _shortBreakDuration,
                PomodoroMode.LongBreak => _longBreakDuration,
                _ => _focusDuration
            };
            _state = PomodoroState.Stopped;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            _remainingTime = _currentTotalDuration;
            RaiseStatusChanged();
        }
    }

    private void OnTick(object? state)
    {
        if (_disposed) return;

        bool sessionFinished = false;

        lock (_syncLock)
        {
            if (_state != PomodoroState.Running) return;

            if (_remainingTime > TimeSpan.FromSeconds(1))
            {
                _remainingTime = _remainingTime.Subtract(TimeSpan.FromSeconds(1));
            }
            else
            {
                _remainingTime = TimeSpan.Zero;
                sessionFinished = true;
            }

            if (!sessionFinished)
            {
                RaiseStatusChanged();
                return;
            }

            AdvanceToNextSession(playNotification: true);
        }
    }

    private void AdvanceToNextSession(bool playNotification)
    {
        if (playNotification)
        {
            try
            {
                SystemSounds.Asterisk.Play();
            }
            catch { }
        }

        if (_mode == PomodoroMode.Focus)
        {
            _completedSessions++;
            if (_completedSessions % 4 == 0)
            {
                _mode = PomodoroMode.LongBreak;
                _currentTotalDuration = _longBreakDuration;
            }
            else
            {
                _mode = PomodoroMode.ShortBreak;
                _currentTotalDuration = _shortBreakDuration;
            }
        }
        else
        {
            _mode = PomodoroMode.Focus;
            _currentTotalDuration = _focusDuration;
        }

        _remainingTime = _currentTotalDuration;
        _state = PomodoroState.Paused; // Pause waiting for user to start the next session
        _timer.Change(Timeout.Infinite, Timeout.Infinite);

        RaiseStatusChanged();
    }

    private PomodoroStatus BuildStatusUnchecked()
    {
        double progress = 100.0;
        if (_currentTotalDuration.TotalSeconds > 0)
        {
            progress = Math.Clamp((_remainingTime.TotalSeconds / _currentTotalDuration.TotalSeconds) * 100.0, 0.0, 100.0);
        }

        return new PomodoroStatus
        {
            State = _state,
            Mode = _mode,
            RemainingTime = _remainingTime,
            TotalDuration = _currentTotalDuration,
            ProgressPercent = progress,
            CompletedSessions = _completedSessions
        };
    }

    private void RaiseStatusChanged()
    {
        var status = BuildStatusUnchecked();
        StatusChanged?.Invoke(this, status);
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();
        }
    }
}
