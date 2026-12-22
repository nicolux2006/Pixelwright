namespace Pixelwright.Core;

/// <summary>
/// PIXELWRIGHT_DATA redirects settings and log to another folder. Such a test copy also gets its own
/// names for mutex, window, pipe and registry values, so it can run next to the real one.
/// </summary>
public static class InstanceName
{
    public static string? DataFolder { get; } = Environment.GetEnvironmentVariable("PIXELWRIGHT_DATA") is { Length: > 0 } f ? f : null;
    public static string Suffix { get; } = DataFolder is null ? "" : ".Test";
}
