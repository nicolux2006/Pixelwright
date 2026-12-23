using System.ComponentModel;
using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Pixelwright.Agent;

/// <summary>
/// For a silent installation for all users by a management tool: ends the copies of signed-in users
/// and starts them again afterwards. Ending is safe at any time, because Pixelwright changes nothing
/// that would have to be restored.
/// </summary>
static class OtherSessions
{
    static readonly string[] Programs = ["Pixelwright", "Pixelwright.Settings"];

    /// <summary>Ends what runs from the folder and writes the sessions in which the agent ran to the file.</summary>
    public static int End(string folder, string listPath)
    {
        folder = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        var sessions = new SortedSet<int>();
        var result = 0;
        foreach (var name in Programs)
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                    try
                    {
                        if (process.Id == Environment.ProcessId || process.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) != true) continue;
                        var session = process.SessionId;
                        process.Kill();
                        if (!process.WaitForExit(5000)) result = 1;
                        else if (name == Programs[0]) sessions.Add(session);
                    }
                    // It ended by itself, or we may not end it.
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { result = 1; }
        File.WriteAllLines(listPath, sessions.Select(s => s.ToString()));
        return result;
    }

    /// <summary>
    /// Starts the agent as the user of each session in the file. Only the system account may do that;
    /// for others it starts at the next sign-in.
    /// </summary>
    public static int Start(string listPath)
    {
        var result = 0;
        foreach (var line in File.ReadAllLines(listPath))
            if (uint.TryParse(line, out var session) && !StartIn(session)) result = 1;
        return result;
    }

    static unsafe bool StartIn(uint session)
    {
        HANDLE token;
        if (!PInvoke.WTSQueryUserToken(session, &token)) return false;
        void* environment = null;
        try
        {
            if (!PInvoke.CreateEnvironmentBlock(&environment, token, false)) return false;
            var command = $"\"{Environment.ProcessPath}\" --background\0".ToCharArray();
            fixed (char* commandLine = command)
            fixed (char* desktop = @"winsta0\default")
            fixed (char* folder = AppContext.BaseDirectory)
            {
                var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW), lpDesktop = desktop };
                PROCESS_INFORMATION process;
                if (!PInvoke.CreateProcessAsUser(token, default, commandLine, null, null, false, PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT, environment, folder, &startup, &process)) return false;
                PInvoke.CloseHandle(process.hThread);
                PInvoke.CloseHandle(process.hProcess);
                return true;
            }
        }
        finally
        {
            if (environment != null) PInvoke.DestroyEnvironmentBlock(environment);
            PInvoke.CloseHandle(token);
        }
    }
}
