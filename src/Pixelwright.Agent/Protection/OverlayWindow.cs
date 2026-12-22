using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent.Protection;

/// <summary>A black window above everything else. Click-through unless it is meant to catch input.</summary>
sealed unsafe class OverlayWindow : IDisposable
{
    const string ClassName = "PixelwrightOverlay";
    const nint ActivateAndEat = 2, NoActivate = 3;
    const WINDOW_EX_STYLE Style = WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_NOACTIVATE;
    static readonly HWND Topmost = (HWND)(-1);
    static readonly HashSet<nint> Catching = [];
    static bool _registered;

    /// <summary>A key, button or finger reached an overlay directly.</summary>
    public static Action? InputReceived;

    public HWND Handle { get; }
    public Rectangle Bounds { get; private set; }
    bool _visible;
    int _alpha = -1;

    public OverlayWindow()
    {
        var instance = (HINSTANCE)(nint)PInvoke.GetModuleHandle((PCWSTR)null);
        fixed (char* className = ClassName)
        {
            if (!_registered)
            {
                var c = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WndProc, hInstance = instance, lpszClassName = className, hbrBackground = PInvoke.CreateSolidBrush((COLORREF)0u) };
                if (PInvoke.RegisterClassEx(&c) == 0) throw new InvalidOperationException("RegisterClassEx failed");
                _registered = true;
            }
            Handle = PInvoke.CreateWindowEx(Style | WINDOW_EX_STYLE.WS_EX_TRANSPARENT, className, null, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, HWND.Null, HMENU.Null, instance, null);
        }
        if (Handle.IsNull) throw new InvalidOperationException("CreateWindowEx failed");
    }

    /// <param name="alpha">0 is invisible, 255 is completely black.</param>
    public void SetAlpha(int alpha)
    {
        if (_alpha == alpha) return;
        _alpha = alpha;
        PInvoke.SetLayeredWindowAttributes(Handle, (COLORREF)0u, (byte)alpha, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
    }

    public void SetCatching(bool on)
    {
        if (on == Catching.Contains(Handle)) return;
        if (on) Catching.Add(Handle); else Catching.Remove(Handle);
        PInvoke.SetWindowLongPtr(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (nint)(uint)(on ? Style : Style | WINDOW_EX_STYLE.WS_EX_TRANSPARENT));
    }

    /// <summary>Shows it, moves it and puts it on top again.</summary>
    public void Place(Rectangle bounds)
    {
        Bounds = bounds;
        _visible = true;
        PInvoke.SetWindowPos(Handle, Topmost, bounds.X, bounds.Y, bounds.Width, bounds.Height, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
    }

    public void Hide()
    {
        if (!_visible) return;
        _visible = false;
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_HIDE);
    }

    /// <summary>The next <see cref="Place"/> counts as new, even at the same position.</summary>
    public void Forget() => Bounds = Rectangle.Empty;

    /// <summary>First visible window above this one that covers a part of it.</summary>
    public HWND FindAbove()
    {
        // The list can change while we walk through it.
        var steps = 0;
        for (var w = PInvoke.GetWindow(Handle, GET_WINDOW_CMD.GW_HWNDPREV); !w.IsNull && steps++ < 1000; w = PInvoke.GetWindow(w, GET_WINDOW_CMD.GW_HWNDPREV))
        {
            if (!PInvoke.IsWindowVisible(w) || ClassOf(w) == ClassName) continue;
            RECT r;
            uint cloaked = 0;
            if (!PInvoke.GetWindowRect(w, &r) || Rectangle.Intersect((Rectangle)r, Bounds).IsEmpty) continue;
            PInvoke.DwmGetWindowAttribute(w, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint));
            if (cloaked == 0) return w;
        }
        return HWND.Null;
    }

    public static string ClassOf(HWND window)
    {
        const int max = 256;
        var name = stackalloc char[max];
        return new string(name, 0, PInvoke.GetClassName(window, name, max));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT WndProc(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        switch (message)
        {
            case PInvoke.WM_SETCURSOR when Catching.Contains(window):
                PInvoke.SetCursor(HCURSOR.Null);
                return (LRESULT)1;
            case PInvoke.WM_MOUSEACTIVATE: return (LRESULT)(Catching.Contains(window) ? ActivateAndEat : NoActivate);
            // The new size comes with the display change.
            case PInvoke.WM_DPICHANGED: return default;
            // Normally the hooks are faster; touch and pen arrive only here.
            case PInvoke.WM_KEYDOWN or PInvoke.WM_SYSKEYDOWN or PInvoke.WM_LBUTTONDOWN or PInvoke.WM_RBUTTONDOWN or PInvoke.WM_MBUTTONDOWN or PInvoke.WM_XBUTTONDOWN
                or PInvoke.WM_MOUSEWHEEL or PInvoke.WM_MOUSEHWHEEL or PInvoke.WM_POINTERDOWN:
                InputReceived?.Invoke();
                return default;
            // Alt+F4 must not reach anything.
            case PInvoke.WM_CLOSE: return default;
        }
        return PInvoke.DefWindowProc(window, message, wParam, lParam);
    }

    public void Dispose()
    {
        Catching.Remove(Handle);
        PInvoke.DestroyWindow(Handle);
    }
}
