namespace Pixelwright.Core.Protection;

/// <summary>Everything the user can choose about protection. Uses "set", because the JSON source generator resets missing "init" properties.</summary>
public sealed record ProtectionOptions
{
    public const int MinSeconds = 10, MaxSeconds = 4 * 60 * 60;

    public bool DimEnabled { get; set; } = true;
    public int DimSeconds { get; set; } = 120;
    /// <summary>Brightness that is left while dimmed, in percent.</summary>
    public int DimBrightness { get; set; } = 30;
    public bool BlackEnabled { get; set; } = true;
    public int BlackSeconds { get; set; } = 300;

    /// <summary>Use the two times below on battery instead of the ones above.</summary>
    public bool BatteryTimes { get; set; }
    public int BatteryDimSeconds { get; set; } = 60;
    public int BatteryBlackSeconds { get; set; } = 120;

    /// <summary>A program that keeps the display on delays protection of a still picture at most this long.</summary>
    public int MaxHoldMinutes { get; set; } = 30;
    public bool LockOnBlack { get; set; }

    public bool TaskbarEnabled { get; set; } = true;
    /// <summary>How much darker the taskbar gets, in percent.</summary>
    public int TaskbarDimming { get; set; } = 50;
    public int TaskbarSeconds { get; set; } = 10;

    public ProtectionOptions Normalize() => this with
    {
        DimSeconds = Math.Clamp(DimSeconds, MinSeconds, MaxSeconds),
        BlackSeconds = Math.Clamp(BlackSeconds, MinSeconds, MaxSeconds),
        BatteryDimSeconds = Math.Clamp(BatteryDimSeconds, MinSeconds, MaxSeconds),
        BatteryBlackSeconds = Math.Clamp(BatteryBlackSeconds, MinSeconds, MaxSeconds),
        DimBrightness = Math.Clamp(DimBrightness, 5, 90),
        MaxHoldMinutes = Math.Clamp(MaxHoldMinutes, 1, 24 * 60),
        TaskbarDimming = Math.Clamp(TaskbarDimming, 10, 100),
        TaskbarSeconds = Math.Clamp(TaskbarSeconds, 1, 600),
    };
}

/// <summary>The times the state machine works with; --test-timings replaces them.</summary>
public sealed record ProtectionTimes(TimeSpan? Dim, TimeSpan? Black, TimeSpan MaxHold, TimeSpan Recheck)
{
    public static readonly TimeSpan DefaultRecheck = TimeSpan.FromMinutes(2);

    public static ProtectionTimes From(ProtectionOptions o, bool onBattery)
    {
        var battery = onBattery && o.BatteryTimes;
        return new(
            o.DimEnabled ? TimeSpan.FromSeconds(battery ? o.BatteryDimSeconds : o.DimSeconds) : null,
            o.BlackEnabled ? TimeSpan.FromSeconds(battery ? o.BatteryBlackSeconds : o.BlackSeconds) : null,
            TimeSpan.FromMinutes(o.MaxHoldMinutes), DefaultRecheck);
    }

    public static ProtectionTimes Test(ProtectionOptions o) => new(
        o.DimEnabled ? TimeSpan.FromSeconds(5) : null, o.BlackEnabled ? TimeSpan.FromSeconds(10) : null,
        TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(5));
}
