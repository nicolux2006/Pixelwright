using Pixelwright.Agent;
using Pixelwright.Agent.Protection;

AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write($"fatal: {e.ExceptionObject}");

switch (args)
{
    case ["--probe", var brightness, .. var areas]: return MotionProbe.Run(int.Parse(brightness), areas);
    case ["--inspect", .. var areas]: return ScreenInspector.Run(areas);
    case ["--update-check"]: return Updater.Check();
    case ["--update-apply", var target, var version, .. var rest]: return Updater.Apply(target, version, rest.Contains("--black"), rest.Contains("--show"));
    case ["--update-machine", var version, var folder]: return Updater.PrepareMachine(version, folder);
    case ["--update-machine-run", var target, var version, var folder]: return Updater.ApplyMachine(target, version, folder);
    case ["--replace", var uninstaller]: return Updater.ReplaceUserInstall(uninstaller);
    case ["--quit", "--all-users"]: return RunningAgent.Quit(allUsers: true);
    case ["--end-sessions", var folder, var list]: return OtherSessions.End(folder, list);
    case ["--start-sessions", var list]: return OtherSessions.Start(list);
    case ["--quit"]: return RunningAgent.Quit();
    case ["--kill"]: return RunningAgent.Kill();
    case ["--uninstall"]:
        Autostart.Set(false);
        return RunningAgent.Quit();
}

// Installed by a management tool: services have no desktop.
using (var self = System.Diagnostics.Process.GetCurrentProcess()) if (self.SessionId == 0) return 5;

#if UPDATE_TEST
// Marks the version that build/Test-Update.ps1 uses to test going back.
if (File.Exists(Path.Combine(AppContext.BaseDirectory, "Settings", "broken"))) return 9;
#endif
var start = StartOptions.Parse(args);
using var single = new Mutex(false, RunningAgent.MutexName);
bool free;
// After a rescue the old process may need a moment to disappear.
try { free = single.WaitOne(start.Restarted ? 10_000 : 0); }
catch (AbandonedMutexException) { free = true; }
if (!free)
{
    // Starting the program again opens its settings.
    if (!start.Background) RunningAgent.OpenSettings();
    return 0;
}
new AgentApp(start).Run();
return 0;

/// <param name="Background">Started with Windows: no window.</param>
/// <param name="Restarted">Started by the rescue thread of a copy that hung.</param>
/// <param name="Black">The display was black before an update.</param>
/// <param name="TestTimings">Seconds instead of minutes.</param>
/// <param name="Evidence">Look at the screen every minute while it is black and write the result to the log.</param>
/// <param name="TestHang">Hang as soon as the display is black, to test the rescue. Only with test timings.</param>
sealed record StartOptions(bool Background, bool Restarted, bool Black, bool TestTimings, bool Evidence, bool TestHang)
{
    public static StartOptions Parse(string[] args)
    {
        var test = args.Contains("--test-timings");
        var restarted = args.Contains("--restarted");
        return new(restarted || args.Contains("--background"), restarted, args.Contains("--black"), test, args.Contains("--evidence"), test && args.Contains("--test-hang"));
    }
}
