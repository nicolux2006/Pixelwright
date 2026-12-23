using System.Text.Json.Serialization;
using Pixelwright.Core.Protection;
using Pixelwright.Core.Settings;

namespace Pixelwright.Core.Ipc;

public enum PipeCommand
{
    SetOptions, SetGeneral, SetAutostart, SetHotkey, ProtectDisplay, ForgetDisplay, IdentifyDisplays, SetExceptions,
    BlackNow, Preview, Pause, Unpause, ShowSetup, FinishSetup, CheckUpdate, InstallUpdate, OpenLog,
}

/// <summary>From the settings window to the agent, one JSON object per line. Unused fields stay null.</summary>
public sealed record PipeRequest
{
    public PipeCommand Command { get; set; }
    public string? Id { get; set; }
    public bool? Flag { get; set; }
    /// <summary>For a pause; without it the pause lasts until the next start.</summary>
    public int? Minutes { get; set; }
    public ProtectionOptions? Options { get; set; }
    public GeneralSettings? General { get; set; }
    /// <summary>Without it the hotkey is removed.</summary>
    public Hotkey? Hotkey { get; set; }
    public List<string>? Programs { get; set; }
}

public sealed record GeneralSettings(string? Language, string? Theme, bool Notifications, bool AutoUpdate);

public sealed record DisplayState(string Id, string Name, bool BuiltIn, bool Protected, bool Connected, int Width, int Height, int Number);

public enum UpdatePhase { Unknown, Checking, UpToDate, Ready, Installing, Failed, RolledBack, OtherUser }

/// <summary>From the agent to the settings window: always the complete state.</summary>
public sealed class PipeState
{
    public AppSettings Settings { get; set; } = new();
    public string Version { get; set; } = "";
    public bool Autostart { get; set; }
    public Stage Stage { get; set; }
    public Obstacle Obstacle { get; set; }
    /// <summary>The program behind an exception.</summary>
    public string? ObstacleDetail { get; set; }
    /// <summary>Null while paused means until the next start.</summary>
    public DateTimeOffset? PausedUntil { get; set; }
    public List<DisplayState> Displays { get; set; } = [];
    public double TodaySeconds { get; set; }
    public double TotalSeconds { get; set; }
    /// <summary>Another program already uses the chosen hotkey.</summary>
    public bool HotkeyTaken { get; set; }
    public bool ShowSetup { get; set; }
    public UpdatePhase Update { get; set; }
    public string? UpdateVersion { get; set; }
    /// <summary>Updates need an administrator.</summary>
    public bool ForAllUsers { get; set; }
    /// <summary>Counts up when the window should come to the front.</summary>
    public int Activate { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(PipeRequest))]
[JsonSerializable(typeof(PipeState))]
public sealed partial class PipeJson : JsonSerializerContext;

public static class PipeName
{
    /// <summary>One pipe per Windows session.</summary>
    public static string For(int sessionId) => $"Pixelwright.Settings.{sessionId}{InstanceName.Suffix}";
}
