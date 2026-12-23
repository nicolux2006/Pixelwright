using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;
using Pixelwright.Core.Updates;

namespace Pixelwright.Agent;

/// <summary>
/// Replaces the program. A copy of the old version does the work. For a copy installed for all users
/// it asks for an administrator; that second process works only in the protected program folder and
/// never starts the agent.
/// </summary>
static partial class Updater
{
    /// <summary>Other name than the agent, so nobody mistakes this process for it.</summary>
    const string Worker = "PixelwrightUpdate.exe";
    const string Started = "started", State = "state.txt", Vault = "update-backup";
    const string Installed = "installed", Restored = "restored", Failure = "failed";
    static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30), SetupTimeout = TimeSpan.FromMinutes(5), StateSlack = TimeSpan.FromSeconds(30);

    /// <summary>Copies this version aside and lets the copy do the rest, which begins with ending this agent. Null if that failed.</summary>
    public static Process? Begin(Version version, bool black, bool showSettings)
    {
        try
        {
            var target = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            var previous = Path.Combine(Folder, "previous");
            CopyAside(target, previous);
            List<string> arguments = ["--update-apply", target, version.ToString(3)];
            if (black) arguments.Add("--black");
            if (showSettings) arguments.Add("--show");
            Log.Write($"installing version {version.ToString(3)}");
            return Process.Start(new ProcessStartInfo(Path.Combine(previous, Worker), arguments) { UseShellExecute = false });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { Log.Write($"update could not be started: {e.Message}"); return null; }
    }

    /// <summary>Runs as the user from the copy of the old version.</summary>
    public static int Apply(string target, string versionText, bool black, bool showSettings)
    {
        if (Versions.Parse(versionText) is not { } version || !Path.IsPathFullyQualified(target) || !File.Exists(Path.Combine(target, Exe))) return 1;
        if (RunningAgent.Quit() != 0) { Log.Write("update: the running copy does not exit, nothing was changed"); return 1; }
        var success = false;
        try
        {
            File.Delete(Path.Combine(Folder, Started));
            success = IsForAllUsers(target) ? ApplyForAll() : ApplyForUser();
        }
        catch (Exception e) { Log.Write($"update failed: {e.Message}"); }
        if (success) { Log.Write($"update: version {versionText} runs"); return 0; }
        using var old = Process.Start(StartInfo(target, black, showSettings));
        return 1;

        bool ApplyForUser()
        {
            var installed = IsInstalled(target);
            var entry = ReadEntry(Registry.CurrentUser);
            var replaced = false;
            try
            {
                Replace(Folder, target, version, forAll: false, () => replaced = true);
                if (StartAndWait(target, version, black, showSettings)) return true;
                Log.Write($"update: version {versionText} did not start in time, going back");
            }
            catch (Exception e) { Log.Write($"update failed: {e.Message}"); }
            File.WriteAllText(FailedPath, versionText);
            if (!replaced) return false;
            EndLeftovers(target);
            CopyProgram(AppContext.BaseDirectory, target);
            if (installed) WriteEntry(Registry.CurrentUser, entry);
            return false;
        }

        bool ApplyForAll()
        {
            var state = Path.Combine(target, Vault, State);
            try
            {
                using var process = Process.Start(new ProcessStartInfo(Path.Combine(target, Exe), ["--update-machine", versionText, Folder]) { UseShellExecute = true, Verb = "runas" });
                process!.WaitForExit();
                if (process.ExitCode != 0) { Log.Write("update: the part with administrator rights could not begin"); return false; }
            }
            // The question was declined: nothing happened, and it may be asked again.
            catch (Win32Exception e) { Log.Write($"update: {e.Message}"); return false; }
            if (WaitForState(state, SetupTimeout + StateSlack, Installed, Failure) is not Installed) { File.WriteAllText(FailedPath, versionText); return false; }
            if (StartAndWait(target, version, black, showSettings)) return true;
            Log.Write($"update: version {versionText} did not start in time, going back");
            File.WriteAllText(FailedPath, versionText);
            EndLeftovers(target);
            WaitForState(state, StartTimeout + StateSlack + StateSlack, Restored, Failure);
            return false;
        }
    }

    /// <summary>With administrator rights, from the program folder: moves everything needed where only administrators can write.</summary>
    public static int PrepareMachine(string versionText, string folder)
    {
        try
        {
            var target = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
            if (!IsForAllUsers(target) || Versions.Parse(versionText) is null) return 1;
            var vault = Path.Combine(target, Vault);
            CopyAside(target, vault);
            foreach (var name in new[] { PackageFor(target), Sums, Signature }) File.Copy(Path.Combine(folder, name), Path.Combine(vault, name));
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(vault, Worker), ["--update-machine-run", target, versionText, folder]) { UseShellExecute = false });
            return process is null ? 1 : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { return 1; }
    }

    /// <summary>With administrator rights, from the protected copy. Only reads in the folder of the user and never starts the agent.</summary>
    public static int ApplyMachine(string target, string versionText, string folder)
    {
        var vault = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        if (Versions.Parse(versionText) is not { } version || vault != Path.Combine(target, Vault)) return 1;
        var entry = ReadEntry(Registry.LocalMachine);
        var replaced = false;
        string? problem = null;
        try
        {
            Replace(vault, target, version, forAll: true, () => replaced = true);
            Report(Installed);
            var started = Path.Combine(folder, Started);
            if (WaitFor(() => HasStarted(started, version), StartTimeout + StateSlack))
            {
                // The rest goes away with the next update or the uninstaller.
                Directory.Delete(Path.Combine(vault, SettingsFolder), recursive: true);
                File.Delete(Path.Combine(vault, PackageFor(target)));
                return 0;
            }
        }
        catch (Exception e) { problem = e.Message; }
        try
        {
            if (replaced)
            {
                EndLeftovers(target);
                CopyProgram(vault, target);
                WriteEntry(Registry.LocalMachine, entry);
            }
            Report(problem is null ? Restored : $"{Failure}: {problem}");
        }
        catch (Exception e) { Report($"{Failure}: going back failed: {e.Message}"); }
        return 1;

        void Report(string text)
        {
            var path = Path.Combine(vault, State);
            File.WriteAllText(path + ".tmp", text);
            Retry(() => File.Move(path + ".tmp", path, overwrite: true));
        }
    }

    /// <summary>Checked right before use; while the file is open for reading, nobody can change it.</summary>
    static void Replace(string folder, string target, Version version, bool forAll, Action replacing)
    {
        var package = PackageFor(target);
        var sums = ReadSums(folder);
        if (sums.Version != version || !Versions.IsNewer(version, Current)) throw new InvalidDataException("this is not the expected version");
        using var content = new FileStream(Path.Combine(folder, package), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!sums.Matches(package, content)) throw new InvalidDataException("the downloaded file is damaged");
        content.Position = 0;
        if (!IsInstalled(target))
        {
            var unpacked = Path.Combine(folder, "new");
            if (Directory.Exists(unpacked)) Directory.Delete(unpacked, recursive: true);
            ZipFile.ExtractToDirectory(content, unpacked);
            if (!File.Exists(Path.Combine(unpacked, Exe))) throw new InvalidDataException("the ZIP contains no program");
            replacing();
            CopyProgram(unpacked, target);
            return;
        }
        replacing();
        // /NOSTART is ours: the process of the user starts the new version and watches it.
        using var process = Process.Start(new ProcessStartInfo(content.Name, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", forAll ? "/ALLUSERS" : "/CURRENTUSER", "/NOSTART=1"]) { UseShellExecute = false })
            ?? throw new IOException("the installer did not start");
        if (!process.WaitForExit(SetupTimeout)) { process.Kill(entireProcessTree: true); throw new IOException("the installer takes too long"); }
        if (process.ExitCode != 0) throw new IOException($"the installer reports {process.ExitCode}");
    }

    static void CopyAside(string target, string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        CopyProgram(target, folder);
        File.Copy(Path.Combine(folder, Exe), Path.Combine(folder, Worker));
    }

    /// <summary>Only the files of the program; a portable folder may contain other things of the user.</summary>
    static void CopyProgram(string from, string to)
    {
        Directory.CreateDirectory(to);
        var settings = Path.Combine(to, SettingsFolder);
        // Ours only if our program is in it.
        if (File.Exists(Path.Combine(settings, "Pixelwright.Settings.exe"))) Retry(() => Directory.Delete(settings, recursive: true));
        foreach (var name in new[] { Exe, "LICENSE.txt" })
            if (File.Exists(Path.Combine(from, name))) Retry(() => File.Copy(Path.Combine(from, name), Path.Combine(to, name), overwrite: true));
        var source = Path.Combine(from, SettingsFolder);
        if (!Directory.Exists(source)) return;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(settings, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }
    }

    /// <summary>A program that has just ended, or a virus scanner, can keep a file busy for a moment.</summary>
    static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20) { Thread.Sleep(250); }
        }
    }

    static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        for (var end = Clock.Now + timeout; Clock.Now < end; Thread.Sleep(100)) if (condition()) return true;
        return false;
    }

    /// <summary>The first of the wanted states that appears, or null.</summary>
    static string? WaitForState(string path, TimeSpan timeout, params string[] wanted)
    {
        string? found = null;
        WaitFor(() =>
        {
            try
            {
                if (!File.Exists(path)) return false;
                var text = File.ReadAllText(path);
                found = wanted.FirstOrDefault(w => text.StartsWith(w, StringComparison.Ordinal));
                if (found == Failure) Log.Write($"update {text}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return found is not null;
        }, timeout);
        return found;
    }

    static bool HasStarted(string path, Version version)
    {
        try { return File.Exists(path) && File.ReadAllText(path) == version.ToString(3); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static ProcessStartInfo StartInfo(string target, bool black, bool showSettings)
    {
        List<string> arguments = [];
        if (!showSettings) arguments.Add("--background");
        if (black) arguments.Add("--black");
        return new(Path.Combine(target, Exe), arguments) { UseShellExecute = false };
    }

    static bool StartAndWait(string target, Version version, bool black, bool showSettings)
    {
        using var process = Process.Start(StartInfo(target, black, showSettings));
        var started = Path.Combine(Folder, Started);
        return process is not null && WaitFor(() => HasStarted(started, version) || process.HasExited, StartTimeout) && HasStarted(started, version);
    }

    /// <summary>Ends whatever still runs from the program folder; it would keep the files busy.</summary>
    static void EndLeftovers(string target)
    {
        foreach (var name in new[] { "Pixelwright", "Pixelwright.Settings" })
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                    try
                    {
                        if (process.MainModule?.FileName.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) != true) continue;
                        process.Kill();
                        process.WaitForExit(3000);
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
    }

    // Windows shows name and version from there; they must fit again after going back.
    static Dictionary<string, string> ReadEntry(RegistryKey root)
    {
        using var key = root.OpenSubKey(UninstallKey);
        return new[] { "DisplayName", "DisplayVersion" }.Where(n => key?.GetValue(n) is string).ToDictionary(n => n, n => (string)key!.GetValue(n)!);
    }

    static void WriteEntry(RegistryKey root, Dictionary<string, string> entry)
    {
        using var key = root.OpenSubKey(UninstallKey, writable: true);
        foreach (var (name, value) in entry) key?.SetValue(name, value);
    }

    /// <summary>
    /// Called by the installer for all users, as the signed-in user: removes the copy installed only
    /// for this user. Settings stay, autostart now points here.
    /// </summary>
    public static int ReplaceUserInstall(string uninstaller)
    {
        try
        {
            var autostart = Autostart.IsEnabled;
            using (var process = Process.Start(new ProcessStartInfo(uninstaller, ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"]) { UseShellExecute = false })) process?.WaitForExit(StartTimeout);
            // The uninstaller continues in a copy of itself and deletes its own file last.
            WaitFor(() => !File.Exists(uninstaller), StartTimeout);
            if (autostart) Autostart.Set(true);
            Log.Write($"copy for one user replaced, autostart {autostart}");
            return File.Exists(uninstaller) ? 1 : 0;
        }
        catch (Exception e) { Log.Write($"replacing the copy for one user failed: {e.Message}"); return 1; }
    }
}
