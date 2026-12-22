using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent.Protection;

/// <summary>
/// Emergency exit. While the display is black a second thread checks once a second that the program
/// still answers and that no input goes unnoticed. Otherwise it ends the whole process; Windows then
/// removes the black windows and the input hooks.
/// </summary>
sealed unsafe class Rescue(HWND window, InputGuard guard, Action wake)
{
    const uint AnswerMs = 1500;
    static readonly TimeSpan Interval = TimeSpan.FromSeconds(1), Unseen = TimeSpan.FromSeconds(1.5), WakeTimeout = TimeSpan.FromSeconds(3), NoRestartBefore = TimeSpan.FromMinutes(10);
    readonly ManualResetEvent _active = new(false);
    Thread? _thread;
    volatile bool _on;

    public void Set(bool on)
    {
        _on = on;
        if (on && _thread is null)
        {
            _thread = new Thread(Watch, 256 * 1024) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
        if (on) _active.Set(); else _active.Reset();
    }

    void Watch()
    {
        var silent = 0;
        TimeSpan? asked = null;
        while (true)
        {
            _active.WaitOne();
            Thread.Sleep(Interval);
            if (!_on) { (silent, asked) = (0, null); continue; }

            nuint result;
            var answered = PInvoke.SendMessageTimeout(window, PInvoke.WM_NULL, 0, 0, SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_BLOCK, AnswerMs, &result) != 0;
            silent = answered ? 0 : silent + 1;
            if (silent >= 2) End("the program does not answer");

            if (asked is null && Clock.LastInput > guard.Seen + Unseen) { asked = Clock.Now; Log.Write("rescue: input was not noticed, waking"); wake(); }
            else if (asked is { } since && Clock.Now - since > WakeTimeout) End("the display stays black in spite of input");
        }
    }

    static void End(string reason)
    {
        Log.Write($"rescue: {reason}, ending the process");
        using var self = Process.GetCurrentProcess();
        // Without protection the picture would stand still for hours. Not again and again, though.
        if (DateTime.Now - self.StartTime > NoRestartBefore)
            try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--restarted"]) { UseShellExecute = false })?.Dispose(); }
            catch (Exception e) { Log.Write($"rescue: restart failed: {e.Message}"); }
        PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 9);
    }
}
