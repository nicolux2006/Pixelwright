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
    static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(10);

    public static string MutexName => @"Local\Pixelwright" + InstanceName.Suffix;
    static HWND Window => PInvoke.FindWindow(MessageWindow.ClassName, AgentApp.WindowName);

    public static void OpenSettings()
    {
        PInvoke.AllowSetForegroundWindow(AnyProcess);
        PInvoke.PostMessage(Window, AgentApp.OpenSettingsMessage, 0, 0);
    }

    /// <summary>Asks it to exit and waits. 1 if it is still there.</summary>
    public static int Quit()
    {
        if (!Window.IsNull) PInvoke.PostMessage(Window, PInvoke.WM_CLOSE, 0, 0);
        using var single = new Mutex(false, MutexName);
        try { if (!single.WaitOne(QuitTimeout)) return 1; }
        catch (AbandonedMutexException) { }
        single.ReleaseMutex();
        return 0;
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
