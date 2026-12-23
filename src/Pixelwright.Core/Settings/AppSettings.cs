using System.Text.Json.Serialization;
using Pixelwright.Core.Protection;

namespace Pixelwright.Core.Settings;

public sealed class AppSettings
{
    /// <summary>"de", "en" or null for the Windows language.</summary>
    public string? Language { get; set; }
    /// <summary>"light", "dark" or null for the Windows setting. Settings window and menu.</summary>
    public string? Theme { get; set; }
    public bool Notifications { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Until then nothing is protected and nothing is downloaded.</summary>
    public bool SetupDone { get; set; }
    public ProtectionOptions Protection { get; set; } = new();
    public Hotkey? BlackHotkey { get; set; }
    public List<DisplayChoice> Displays { get; set; } = [];
    /// <summary>File names of programs, for example "game.exe".</summary>
    public List<string> Exceptions { get; set; } = [];

    public AppSettings Normalize()
    {
        Language = Language is "de" or "en" ? Language : null;
        Theme = Theme is "light" or "dark" ? Theme : null;
        Protection = (Protection ?? new()).Normalize();
        BlackHotkey = BlackHotkey is { IsValid: true } ? BlackHotkey : null;
        Displays = [.. (Displays ?? []).Where(d => !string.IsNullOrWhiteSpace(d?.Id)).DistinctBy(d => d.Id)];
        Exceptions = [.. (Exceptions ?? []).Select(ProgramName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        return this;
    }

    /// <summary>Accepts a name or a path; null if it cannot be a program.</summary>
    public static string? ProgramName(string? text)
    {
        var name = text?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
        if (name.Length is 0 or > 200 || name.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0) return null;
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
    }

    /// <summary>The user's choice; a display that was never seen is protected only if it is built in.</summary>
    public bool IsProtected(string id, bool builtIn) => Displays.Find(d => d.Id == id)?.Protected ?? builtIn;
}

public sealed record DisplayChoice(string Id, string Name, bool BuiltIn, bool Protected);

/// <summary>Modifiers and virtual key code as RegisterHotKey expects them.</summary>
public sealed record Hotkey(uint Modifiers, uint Key)
{
    public const uint Alt = 1, Control = 2, Shift = 4, Windows = 8;
    const uint F1 = 0x70, F24 = 0x87;

    /// <summary>Shift alone would take a normal key away from every program; function keys may stand alone.</summary>
    [JsonIgnore]
    public bool IsValid => Key is > 0 and < 0xFF && Modifiers < 16 && (Key is >= F1 and <= F24 || (Modifiers & (Alt | Control | Windows)) != 0);
}

/// <summary>How long the displays were black.</summary>
public sealed class Statistics
{
    public DateOnly Day { get; set; }
    public double TodaySeconds { get; set; }
    public double TotalSeconds { get; set; }

    public void Add(TimeSpan duration, DateOnly today)
    {
        if (duration < TimeSpan.Zero) return;
        if (Day != today) (Day, TodaySeconds) = (today, 0);
        TodaySeconds = Math.Min(TodaySeconds + duration.TotalSeconds, 24 * 3600);
        TotalSeconds += duration.TotalSeconds;
    }

    public double Today(DateOnly today) => Day == today ? TodaySeconds : 0;

    public Statistics Normalize()
    {
        if (!(TodaySeconds is >= 0 and <= 24 * 3600)) TodaySeconds = 0;
        if (!(TotalSeconds >= TodaySeconds) || !double.IsFinite(TotalSeconds)) TotalSeconds = TodaySeconds;
        return this;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Statistics))]
public sealed partial class CoreJson : JsonSerializerContext;
