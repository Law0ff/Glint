using System;
using System.Windows.Threading;

namespace TopDock.Services;

public enum PomodoroPhase { Focus, Break }

public sealed class PomodoroTimer
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    TimeSpan _focus, _break, _remaining;
    DateTime _endsAtUtc;

    public PomodoroTimer(int focusMinutes, int breakMinutes)
    {
        SetDurations(focusMinutes, breakMinutes);
        _timer.Tick += OnTimerTick;
    }

    /// <summary>Her durum değişikliğinde ve çalışırken ~4 kez/sn tetiklenir.</summary>
    public event Action? Tick;

    /// <summary>Bir faz bittiğinde biten fazla birlikte tetiklenir.</summary>
    public event Action<PomodoroPhase>? PhaseCompleted;

    public PomodoroPhase Phase { get; private set; } = PomodoroPhase.Focus;
    public bool IsRunning { get; private set; }
    public TimeSpan Duration => Phase == PomodoroPhase.Focus ? _focus : _break;

    public TimeSpan Remaining
    {
        get
        {
            if (!IsRunning) return _remaining;
            var left = _endsAtUtc - DateTime.UtcNow;
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    public double RemainingFraction =>
        Duration.TotalSeconds <= 0 ? 0 : Remaining.TotalSeconds / Duration.TotalSeconds;

    public void SetDurations(int focusMinutes, int breakMinutes)
    {
        _focus = TimeSpan.FromMinutes(Math.Clamp(focusMinutes, 1, 180));
        _break = TimeSpan.FromMinutes(Math.Clamp(breakMinutes, 1, 60));
        if (!IsRunning)
        {
            _remaining = Duration;
            Tick?.Invoke();
        }
    }

    public void Start()
    {
        if (IsRunning) return;
        _endsAtUtc = DateTime.UtcNow + _remaining;
        IsRunning = true;
        _timer.Start();
        Tick?.Invoke();
    }

    public void Pause()
    {
        if (!IsRunning) return;
        _remaining = Remaining;
        IsRunning = false;
        _timer.Stop();
        Tick?.Invoke();
    }

    public void Toggle()
    {
        if (IsRunning) Pause();
        else Start();
    }

    public void Reset()
    {
        _timer.Stop();
        IsRunning = false;
        Phase = PomodoroPhase.Focus;
        _remaining = _focus;
        Tick?.Invoke();
    }

    void OnTimerTick(object? sender, EventArgs e)
    {
        if (Remaining > TimeSpan.Zero)
        {
            Tick?.Invoke();
            return;
        }

        var finished = Phase;
        _timer.Stop();
        IsRunning = false;
        Phase = finished == PomodoroPhase.Focus ? PomodoroPhase.Break : PomodoroPhase.Focus;
        _remaining = Duration;
        PhaseCompleted?.Invoke(finished);

        // Odak bitince mola otomatik başlar; mola bitince yeni odak için bekler.
        if (finished == PomodoroPhase.Focus) Start();
        else Tick?.Invoke();
    }

    public static string Format(TimeSpan time)
    {
        int seconds = (int)Math.Ceiling(time.TotalSeconds);
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }
}
