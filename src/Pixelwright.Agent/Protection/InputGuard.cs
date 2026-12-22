using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Pixelwright.Core.Protection;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent.Protection;

/// <summary>
/// Notices input while something is dark. While dimmed input passes through (raw input). While black
/// the first key or click only wakes the display and is swallowed, including its release (hooks).
/// Never stores or logs what was typed.
/// </summary>
sealed unsafe class InputGuard(HWND owner, Action wake)
{
    public const nuint SafetyTimer = 12, DrainTimer = 13;
    const uint SafetyMs = 1000, DrainMs = 4000;
    const int BaseDpi = 96, PointerThreshold = 12;
    /// <summary>Input newer than the last one seen here by this much was not seen at all.</summary>
    static readonly TimeSpan Unseen = TimeSpan.FromMilliseconds(400);
    /// <summary>After "black now" the hand is still on the mouse.</summary>
    static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(800);
    static readonly (ushort Page, ushort Usage)[] RawDevices = [(1, 6), (1, 2), (0x0D, 4), (0x0D, 2)]; // keyboard, mouse, touch, pen

    static InputGuard? _hooked;
    readonly HashSet<uint> _swallowed = [];
    PointerFilter _pointer = new(PointerThreshold);
    HHOOK _keyboard, _mouse;
    Stage _stage;
    bool _waking;
    TimeSpan _graceEnd;
    long _seen;

    /// <summary>Time of the last input noticed here, readable from the rescue thread.</summary>
    public TimeSpan Seen => TimeSpan.FromMilliseconds(Volatile.Read(ref _seen));

    public void Set(Stage stage)
    {
        if (stage == _stage) return;
        var before = _stage;
        _stage = stage;
        See();
        _pointer = new((int)(PointerThreshold * Math.Max(PInvoke.GetDpiForSystem(), BaseDpi) / BaseDpi));
        if ((before == Stage.Dim) != (stage == Stage.Dim)) ListenRaw(stage == Stage.Dim);
        if (stage == Stage.Dim) PInvoke.SetTimer(owner, SafetyTimer, SafetyMs, null); else PInvoke.KillTimer(owner, SafetyTimer);
        if (stage == Stage.Black)
        {
            _waking = false;
            _graceEnd = Clock.Now + Grace;
            Hook();
        }
        else if (before == Stage.Black)
        {
            if (_swallowed.Count == 0) Unhook();
            // The key that woke the display is still down; its release belongs to it.
            else PInvoke.SetTimer(owner, DrainTimer, DrainMs, null);
        }
    }

    void See() => Volatile.Write(ref _seen, Environment.TickCount64);

    void Wake()
    {
        if (_waking || Clock.Now < _graceEnd) return;
        _waking = true;
        wake();
    }

    /// <summary>Touch, pen or a key that reached the overlay itself.</summary>
    public void OnWindowInput() { See(); if (_stage == Stage.Black) Wake(); }

    // --- dimmed

    void ListenRaw(bool on)
    {
        const RAWINPUTDEVICE_FLAGS sink = RAWINPUTDEVICE_FLAGS.RIDEV_INPUTSINK, remove = RAWINPUTDEVICE_FLAGS.RIDEV_REMOVE;
        var devices = stackalloc RAWINPUTDEVICE[RawDevices.Length];
        for (var i = 0; i < RawDevices.Length; i++)
            devices[i] = new() { usUsagePage = RawDevices[i].Page, usUsage = RawDevices[i].Usage, dwFlags = on ? sink : remove, hwndTarget = on ? owner : HWND.Null };
        if (!PInvoke.RegisterRawInputDevices(devices, (uint)RawDevices.Length, (uint)sizeof(RAWINPUTDEVICE)) && on) Log.Write("raw input is not available");
        _waking = false;
    }

    public void OnRawInput(nint handle)
    {
        const ushort absolute = 1;
        if (_stage != Stage.Dim) return;
        See();
        // Reports of touch screens can be longer than the structure; for them the arrival is enough.
        RAWINPUT input;
        var size = (uint)sizeof(RAWINPUT);
        var read = PInvoke.GetRawInputData((HRAWINPUT)handle, RAW_INPUT_DATA_COMMAND_FLAGS.RID_INPUT, &input, &size, (uint)sizeof(RAWINPUTHEADER));
        const uint mouseType = 0;
        if (read != uint.MaxValue && input.header.dwType == mouseType)
        {
            var m = input.data.mouse;
            if (m.Anonymous.Anonymous.usButtonFlags == 0 && ((ushort)m.usFlags & absolute) == 0 && !_pointer.Moved(m.lLastX, m.lLastY, Clock.Now)) return;
        }
        if (_waking) return;
        _waking = true;
        wake();
    }

    /// <summary>Input can stay invisible to us, for example in a program running as administrator.</summary>
    public void OnSafetyTimer()
    {
        if (_stage != Stage.Dim || Clock.LastInput <= Seen + Unseen || _waking) return;
        _waking = true;
        wake();
    }

    // --- black

    void Hook()
    {
        PInvoke.KillTimer(owner, DrainTimer);
        _swallowed.Clear();
        _hooked = this;
        if (!_keyboard.IsNull) return;
        var module = (HINSTANCE)(nint)PInvoke.GetModuleHandle((PCWSTR)null);
        _keyboard = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &OnKey, module, 0);
        _mouse = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, &OnMouse, module, 0);
        if (_keyboard.IsNull || _mouse.IsNull) Log.Write("input hooks are not available");
    }

    public void Unhook()
    {
        PInvoke.KillTimer(owner, DrainTimer);
        if (!_keyboard.IsNull) PInvoke.UnhookWindowsHookEx(_keyboard);
        if (!_mouse.IsNull) PInvoke.UnhookWindowsHookEx(_mouse);
        _keyboard = _mouse = HHOOK.Null;
        _swallowed.Clear();
        _hooked = null;
    }

    /// <returns>True if the event must not reach anybody.</returns>
    bool Press(uint key)
    {
        // Already awake: only the repetition of the key that woke the display.
        if (_stage != Stage.Black || _waking) return _swallowed.Contains(key);
        _swallowed.Add(key);
        Wake();
        return true;
    }

    /// <summary>The release of a key pressed before the display turned black has to get through, otherwise it stays down.</summary>
    bool Release(uint key)
    {
        if (!_swallowed.Remove(key)) return false;
        if (_stage != Stage.Black && _swallowed.Count == 0) PInvoke.SetTimer(owner, DrainTimer, 1, null);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT OnKey(int code, WPARAM message, LPARAM data)
    {
        if (code >= 0 && _hooked is { } g)
        {
            g.See();
            var key = ((KBDLLHOOKSTRUCT*)data.Value)->vkCode;
            if ((uint)message.Value is PInvoke.WM_KEYDOWN or PInvoke.WM_SYSKEYDOWN ? g.Press(key) : g.Release(key)) return (LRESULT)1;
        }
        return PInvoke.CallNextHookEx(HHOOK.Null, code, message, data);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT OnMouse(int code, WPARAM message, LPARAM data)
    {
        // Codes above every virtual key, one per button.
        const uint left = 0x10001, right = 0x10002, middle = 0x10003, extra = 0x10010;
        if (code >= 0 && _hooked is { } g)
        {
            g.See();
            var info = (MSLLHOOKSTRUCT*)data.Value;
            var x = extra + (info->mouseData >> 16);
            var swallow = (uint)message.Value switch
            {
                PInvoke.WM_LBUTTONDOWN => g.Press(left),
                PInvoke.WM_LBUTTONUP => g.Release(left),
                PInvoke.WM_RBUTTONDOWN => g.Press(right),
                PInvoke.WM_RBUTTONUP => g.Release(right),
                PInvoke.WM_MBUTTONDOWN => g.Press(middle),
                PInvoke.WM_MBUTTONUP => g.Release(middle),
                PInvoke.WM_XBUTTONDOWN => g.Press(x),
                PInvoke.WM_XBUTTONUP => g.Release(x),
                PInvoke.WM_MOUSEMOVE => g.Move(info->pt),
                PInvoke.WM_MOUSEWHEEL or PInvoke.WM_MOUSEHWHEEL => g.Wheel(),
                _ => false,
            };
            if (swallow) return (LRESULT)1;
        }
        return PInvoke.CallNextHookEx(HHOOK.Null, code, message, data);
    }

    bool Move(System.Drawing.Point to)
    {
        if (_stage != Stage.Black || _waking) return false;
        System.Drawing.Point from;
        PInvoke.GetCursorPos(&from);
        if (_pointer.Moved(to.X - from.X, to.Y - from.Y, Clock.Now)) Wake();
        // The pointer stands still while black, so it cannot appear anywhere.
        return true;
    }

    bool Wheel()
    {
        if (_stage != Stage.Black || _waking) return false;
        Wake();
        return true;
    }
}
