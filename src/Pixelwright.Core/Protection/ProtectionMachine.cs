namespace Pixelwright.Core.Protection;

/// <summary>
/// Decides when the displays are dimmed and turned black. Knows no clock and no Win32: every call
/// gets the current time and returns what has to be done.
/// </summary>
public sealed class ProtectionMachine(ProtectionTimes times, Conditions conditions, TimeSpan now)
{
    ProtectionTimes _times = times;
    Conditions _conditions = conditions;
    /// <summary>Last input, last video or the moment protection became possible.</summary>
    TimeSpan _activity = now;
    TimeSpan _dimmedAt, _nextCheck = TimeSpan.MinValue;
    TimeSpan? _pausedUntil;
    int _probe, _lastProbe;
    bool _lockOnBlack;
    /// <summary>Black on request: stays although protection is off or paused.</summary>
    bool _manual;
    Obstacle _held;
    readonly List<Effect> _effects = [];

    public Stage Stage { get; private set; }
    public bool Paused => _pausedUntil is not null;
    /// <summary>Null while not paused, MaxValue until the next start.</summary>
    public TimeSpan? PausedUntil => _pausedUntil;

    public Obstacle Obstacle => Blocked is not Obstacle.None and var blocked ? blocked : Stage == Stage.None ? _held : Obstacle.None;

    Obstacle Blocked => _conditions switch
    {
        { Locked: true } => Obstacle.Locked,
        { Remote: true } => Obstacle.Remote,
        { HasDisplay: false } => Obstacle.NoDisplay,
        { Enabled: false } => Obstacle.Off,
        _ when Paused => Obstacle.Paused,
        { Exception: not null } => Obstacle.Exception,
        _ => Obstacle.None,
    };

    public IReadOnlyList<Effect> Start(TimeSpan now) => Run(now);

    public IReadOnlyList<Effect> SetTimes(ProtectionTimes times, bool lockOnBlack, TimeSpan now)
    {
        (_times, _lockOnBlack) = (times, lockOnBlack);
        _nextCheck = TimeSpan.MinValue;
        return Run(now);
    }

    public IReadOnlyList<Effect> SetConditions(Conditions conditions, TimeSpan now)
    {
        if (conditions == _conditions) return [];
        var before = Blocked;
        _conditions = conditions;
        // Locked, remote or without a display there is nothing left that could stay black.
        if (_manual && Blocked is Obstacle.Locked or Obstacle.Remote or Obstacle.NoDisplay) _manual = false;
        // The waiting time starts again, so nothing turns dark at the moment an obstacle goes away.
        if (before != Obstacle.None && Blocked == Obstacle.None) Active(now);
        return Run(now);
    }

    public IReadOnlyList<Effect> Pause(TimeSpan? duration, TimeSpan now)
    {
        _pausedUntil = duration is { } d ? now + d : TimeSpan.MaxValue;
        _manual = false;
        return Run(now);
    }

    public IReadOnlyList<Effect> Unpause(TimeSpan now)
    {
        _pausedUntil = null;
        Active(now);
        return Run(now);
    }

    /// <summary>Input while something is dark. Tiny mouse movements never get here.</summary>
    public IReadOnlyList<Effect> UserInput(TimeSpan now)
    {
        if (Stage == Stage.None && _probe == 0) return [];
        _manual = false;
        Active(now);
        Change(Stage.None);
        return Run(now);
    }

    /// <summary>After standby everything starts from the beginning.</summary>
    public IReadOnlyList<Effect> Resumed(TimeSpan now)
    {
        // Black on purpose stays black: a computer that wakes up by itself has nobody in front of it.
        if (Stage != Stage.Black) { Active(now); Change(Stage.None); }
        return Run(now);
    }

    public IReadOnlyList<Effect> BlackNow(TimeSpan now)
    {
        if (Stage != Stage.Black && Blocked is not (Obstacle.Locked or Obstacle.Remote or Obstacle.NoDisplay))
        {
            _manual = true;
            Change(Stage.Black);
        }
        return Run(now);
    }

    public IReadOnlyList<Effect> TimerElapsed(Reading reading, TimeSpan now)
    {
        if (_pausedUntil <= now) { _pausedUntil = null; Active(now); }
        Read(reading);
        return Run(now);
    }

    public IReadOnlyList<Effect> ProbeFinished(int id, Motion motion, Reading reading, TimeSpan now)
    {
        if (id != _probe) return [];
        _probe = 0;
        Read(reading);
        if (Due() is { } due && due <= now)
        {
            if (motion == Motion.Strong || (motion == Motion.Weak && reading.DisplayRequired))
            {
                Active(now);
                Change(Stage.None);
                _held = Obstacle.Video;
            }
            else if (reading.DisplayRequired && now - _activity < _times.MaxHold)
            {
                _held = Obstacle.KeptAwake;
                var end = _activity + _times.MaxHold;
                _nextCheck = end < now + _times.Recheck ? end : now + _times.Recheck;
            }
            else
            {
                _held = Obstacle.None;
                var dim = Stage == Stage.None && _times.Dim is { } d && !(_times.Black <= d);
                if (dim) _dimmedAt = now;
                Change(dim ? Stage.Dim : Stage.Black);
            }
        }
        return Run(now);
    }

    /// <summary>While something is dark only <see cref="UserInput"/> counts, otherwise a wobbling mouse would wake the display.</summary>
    void Read(Reading reading)
    {
        if (Stage != Stage.None || reading.LastInput <= _activity) return;
        Active(reading.LastInput);
    }

    void Active(TimeSpan time)
    {
        _activity = time;
        _nextCheck = TimeSpan.MinValue;
        _held = Obstacle.None;
    }

    /// <summary>When the next stage is due, or null if there is none.</summary>
    TimeSpan? Due()
    {
        TimeSpan? due = (Stage, _times.Dim, _times.Black) switch
        {
            (Stage.None, { } dim, { } black) => _activity + (dim < black ? dim : black),
            (Stage.None, var dim, var black) => _activity + (dim ?? black),
            // If a program delayed dimming, black still follows with the usual distance.
            (Stage.Dim, var dim, { } black) => Max(_activity + black, _dimmedAt + (black - (dim ?? black))),
            _ => null,
        };
        return due is { } d ? Max(d, _nextCheck) : null;
    }

    static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    void Change(Stage stage)
    {
        if (Stage == stage) return;
        Stage = stage;
        _effects.Add(new SetStage(stage));
        if (stage == Stage.Black && _lockOnBlack) _effects.Add(new LockSession());
    }

    IReadOnlyList<Effect> Run(TimeSpan now)
    {
        if (Blocked != Obstacle.None && !_manual) Change(Stage.None);
        var due = Blocked == Obstacle.None ? Due() : _pausedUntil is { } until && until != TimeSpan.MaxValue ? until : null;

        if (Blocked == Obstacle.None && due <= now)
        {
            if (_probe == 0)
            {
                _probe = ++_lastProbe;
                _effects.Add(new StartProbe(_probe));
            }
            _effects.Add(new StopTimer());
        }
        else
        {
            if (_probe != 0) { _probe = 0; _effects.Add(new CancelProbe()); }
            _effects.Add(due is { } d ? new StartTimer(d > now ? d - now : TimeSpan.Zero) : new StopTimer());
        }
        Effect[] result = [.. _effects];
        _effects.Clear();
        return result;
    }
}
