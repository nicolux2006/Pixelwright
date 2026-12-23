using System.Diagnostics;
using Pixelwright.Agent.Shell;
using Pixelwright.Core;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Pixelwright.Agent;

/// <summary>Talks to the agent that is already running in this session.</summary>
static class RunningAgent
{
    const uint AnyProcess = uint.MaxValue;
    static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(10), QuitRepeat = TimeSpan.FromMilliseconds(500);

    public static string MutexName => @"Local\Pixelwright" + InstanceName.Suffix;
    static HWND Window => PInvoke.FindWindow(MessageWindow.ClassName, AgentApp.WindowName);

    public static void OpenSettings()
    {
        PInvoke.AllowSetForegroundWindow(AnyProcess);
        PInvoke.PostMessage(Window, AgentApp.OpenSettingsMessage, 0, 0);
    }

    /// <summary>
    /// Asks it to exit and waits. 1 if it is still there. With <paramref name="allUsers"/> also 2 if it
    /// runs in the session of another user, whom we cannot ask.
    /// </summary>
    public static int Quit(bool allUsers = false)
    {
        Ask();
        try
        {
            using var single = new Mutex(false, MutexName);
            try
            {
                // One request got lost in a test of the updater, so it is repeated.
                for (var end = Clock.Now + QuitTimeout; !single.WaitOne(QuitRepeat);)
                {
                    if (Clock.Now > end) return 1;
                    Log.Write($"still running, asking again to exit, window found: {!Window.IsNull}");
                    Ask();
                }
            }
            catch (AbandonedMutexException) { }
            single.ReleaseMutex();
        }
        // The administrator account of the installer may not open the mutex of the signed-in user.
        catch (UnauthorizedAccessException)
        {
            for (var end = Clock.Now + QuitTimeout; Others(sameSession: true) > 0; Thread.Sleep(100))
                if (Clock.Now > end) return 1;
        }
        return allUsers && RunsForOtherUser ? 2 : 0;

        static void Ask()
        {
            var window = Window;
            if (!window.IsNull) PInvoke.PostMessage(window, PInvoke.WM_CLOSE, 0, 0);
        }
    }

    /// <summary>In the session of another user, whose copy we cannot end.</summary>
    public static bool RunsForOtherUser => Others(sameSession: false) > 0;

    /// <summary>The updater runs under another file name, so it does not count.</summary>
    static int Others(bool sameSession)
    {
        using var self = Process.GetCurrentProcess();
        var count = 0;
        foreach (var process in Process.GetProcessesByName("Pixelwright"))
            using (process)
                if (process.Id != self.Id && (process.SessionId == self.SessionId) == sameSession) count++;
        return count;
    }

    /// <summary>Emergency exit: ends the agent without asking. Windows removes its windows with it.</summary>
    public static unsafe int Kill()
    {
        uint id = 0;
        if (!Window.IsNull) PInvoke.GetWindowThreadProcessId(Window, &id);
        if (id == 0) return 1;
        using var process = Process.GetProcessById((int)id);
        process.Kill();
        Log.Write("ended by --kill");
        return process.WaitForExit(3000) ? 0 : 1;
    }
}
