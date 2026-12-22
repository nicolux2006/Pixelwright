using Pixelwright.Core;
using Microsoft.Win32;

namespace Pixelwright.Agent;

/// <summary>Entry under HKCU\...\Run, respecting the switch in Task Manager.</summary>
static class Autostart
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    static readonly string Value = "Pixelwright" + InstanceName.Suffix;

    static string Command => $"\"{Environment.ProcessPath}\" --background";

    public static bool IsEnabled
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(Run);
            if (run?.GetValue(Value) is null) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(Approved);
            // An odd first byte means the user turned it off in Task Manager.
            return approved?.GetValue(Value) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
        }
    }

    public static void Set(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(Run);
        if (enabled) run.SetValue(Value, Command);
        else run.DeleteValue(Value, throwOnMissingValue: false);
        using var approved = Registry.CurrentUser.OpenSubKey(Approved, writable: true);
        approved?.DeleteValue(Value, throwOnMissingValue: false);
    }

    /// <summary>A portable copy may have been moved; an entry that still works is left alone.</summary>
    public static void RepairPath()
    {
        using var run = Registry.CurrentUser.OpenSubKey(Run, writable: true);
        if (run?.GetValue(Value) is string command && command != Command && !File.Exists(command.Split('"', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "")) run.SetValue(Value, Command);
    }
}
