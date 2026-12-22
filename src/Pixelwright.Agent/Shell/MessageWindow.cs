using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent.Shell;

/// <summary>Return null for default processing.</summary>
delegate nint? MessageHandler(uint message, nuint wParam, nint lParam);

/// <summary>
/// Hidden top-level window (message-only windows get no broadcasts) with a queue for work posted
/// from other threads.
/// </summary>
sealed unsafe class MessageWindow : IDisposable
{
    public const string ClassName = "PixelwrightWindow";
    const uint WorkMessage = PInvoke.WM_APP + 1;
    static readonly Dictionary<nint, MessageWindow> Windows = [];
    static bool _registered;

    readonly MessageHandler _handler;
    readonly Queue<Action> _work = [];
    readonly Lock _gate = new();

    public HWND Handle { get; }

    public MessageWindow(string name, MessageHandler handler)
    {
        _handler = handler;
        var instance = (HINSTANCE)(nint)PInvoke.GetModuleHandle((PCWSTR)null);
        fixed (char* className = ClassName)
        fixed (char* windowName = name)
        {
            if (!_registered)
            {
                var c = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WndProc, hInstance = instance, lpszClassName = className };
                if (PInvoke.RegisterClassEx(&c) == 0) throw new InvalidOperationException("RegisterClassEx failed");
                _registered = true;
            }
            Handle = PInvoke.CreateWindowEx(0, className, windowName, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, HWND.Null, HMENU.Null, instance, null);
        }
        if (Handle.IsNull) throw new InvalidOperationException("CreateWindowEx failed");
        Windows[(nint)Handle.Value] = this;
    }

    /// <summary>Runs the action on the window's thread. Callable from any thread.</summary>
    public void Post(Action action)
    {
        lock (_gate) _work.Enqueue(action);
        PInvoke.PostMessage(Handle, WorkMessage, 0, 0);
    }

    void RunWork()
    {
        while (true)
        {
            Action action;
            lock (_gate) if (!_work.TryDequeue(out action!)) return;
            action();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT WndProc(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            if (Windows.TryGetValue((nint)hwnd.Value, out var window))
            {
                if (message == WorkMessage) { window.RunWork(); return default; }
                if (window._handler(message, wParam.Value, lParam.Value) is { } result) return (LRESULT)result;
            }
        }
        catch (Exception e) { Log.Write($"message {message:x}: {e}"); }
        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        PInvoke.DestroyWindow(Handle);
        Windows.Remove((nint)Handle.Value);
    }

    public static void RunLoop()
    {
        MSG m;
        while (PInvoke.GetMessage(&m, HWND.Null, 0, 0) > 0)
        {
            PInvoke.TranslateMessage(&m);
            PInvoke.DispatchMessage(&m);
        }
    }
}
