namespace Pixelwright.Core.Protection;

public enum Stage { None, Dim, Black }

/// <summary>Why nothing is protected at the moment.</summary>
public enum Obstacle { None, Off, Paused, NoDisplay, Remote, Locked, Exception, Video, KeptAwake }

/// <summary>What a look at the protected displays showed.</summary>
public enum Motion
{
    None,
    /// <summary>Something larger changes, but little. Only counts as video if a program also keeps the display on.</summary>
    Weak,
    /// <summary>A larger area changes all the time.</summary>
    Strong,
}

/// <summary>Circumstances outside the state machine. Times are any monotonic clock.</summary>
public sealed record Conditions
{
    public bool Enabled { get; init; } = true;
    public bool HasDisplay { get; init; } = true;
    public bool Remote { get; init; }
    public bool Locked { get; init; }
    /// <summary>Program from the exception list that is in the foreground.</summary>
    public string? Exception { get; init; }
}

/// <summary>Time of the last input of any kind, and whether some program asks Windows to keep the display on.</summary>
public readonly record struct Reading(TimeSpan LastInput, bool DisplayRequired);

public abstract record Effect;
public sealed record SetStage(Stage Stage) : Effect;
/// <summary>Replaces a timer that is still running.</summary>
public sealed record StartTimer(TimeSpan Delay) : Effect;
public sealed record StopTimer : Effect;
/// <summary>Look at the protected displays for a few seconds and answer with the same id.</summary>
public sealed record StartProbe(int Id) : Effect;
public sealed record CancelProbe : Effect;
public sealed record LockSession : Effect;
