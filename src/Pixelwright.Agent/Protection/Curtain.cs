using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Pixelwright.Core.Protection;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace Pixelwright.Agent.Protection;

/// <summary>One overlay per protected display, dimmed or black, with a soft transition.</summary>
sealed unsafe class Curtain(HWND owner)
{
    public const nuint FadeTimer = 10, RaiseTimer = 11;
    const int Opaque = 255, FrameMs = 15, RaiseDelayMs = 60;
    static readonly TimeSpan DimTime = TimeSpan.FromMilliseconds(1000), BlackTime = TimeSpan.FromMilliseconds(1200);

    static Curtain? _current;
    readonly List<OverlayWindow> _windows = [];
    List<Rectangle> _areas = [];
    readonly List<HWINEVENTHOOK> _hooks = [];
    Stage _stage;
    int _from, _to, _alpha;
    TimeSpan _start, _duration;
    HWND _previous;
    int _raised;

    public HWND MainWindow => _windows.Count > 0 ? _windows[0].Handle : HWND.Null;
    public bool Covering => _stage != Stage.None;
    public IReadOnlyList<Rectangle> Areas => _areas;

    public void SetAreas(List<Rectangle> areas)
    {
        _areas = areas;
        if (Covering) Arrange();
    }

    public void Show(Stage stage, int brightness)
    {
        if (stage == Stage.None) { Hide(); return; }
        var entering = _stage == Stage.None;
        _stage = stage;
        if (entering) _alpha = 0;
        (_from, _to, _start, _duration) = (_alpha, stage == Stage.Black ? Opaque : Opaque * (100 - brightness) / 100, Clock.Now, stage == Stage.Black ? BlackTime : DimTime);
        Arrange();
        PInvoke.SetTimer(owner, FadeTimer, FrameMs, null);
        if (stage == Stage.Black) { Watch(); TakeFocus(); HidePointer(); }
    }

    public void Hide()
    {
        if (_stage == Stage.None) return;
        _stage = Stage.None;
        PInvoke.KillTimer(owner, FadeTimer);
        PInvoke.KillTimer(owner, RaiseTimer);
        var hadFocus = _windows.Exists(w => w.Handle == PInvoke.GetForegroundWindow());
        // First give the focus back: hiding the active window would let Windows choose another one.
        if (hadFocus && !_previous.IsNull && PInvoke.IsWindow(_previous)) PInvoke.SetForegroundWindow(_previous);
        foreach (var w in _windows) { w.Hide(); w.SetCatching(false); }
        _previous = HWND.Null;
        foreach (var h in _hooks) PInvoke.UnhookWinEvent(h);
        _hooks.Clear();
        _current = null;
        if (_raised > 0) Log.Write($"put on top again {_raised} times");
        _raised = 0;
    }

    void Arrange()
    {
        while (_windows.Count < _areas.Count) _windows.Add(new());
        for (var i = 0; i < _windows.Count; i++)
        {
            if (i >= _areas.Count) { _windows[i].Hide(); continue; }
            _windows[i].SetCatching(_stage == Stage.Black);
            _windows[i].SetAlpha(_alpha);
            _windows[i].Place(_areas[i]);
        }
    }

    public void OnFade()
    {
        var part = Math.Clamp((Clock.Now - _start) / _duration, 0, 1);
        _alpha = (int)Math.Round(_from + (_to - _from) * part);
        foreach (var w in _windows) w.SetAlpha(_alpha);
        if (part >= 1) PInvoke.KillTimer(owner, FadeTimer);
    }

    /// <summary>
    /// With the focus, keys cannot reach the program below even if the hooks see nothing. Windows
    /// refuses it while somebody types elsewhere; then the hooks have to do.
    /// </summary>
    void TakeFocus()
    {
        var before = PInvoke.GetForegroundWindow();
        if (MainWindow.IsNull || _windows.Exists(w => w.Handle == before)) return;
        _previous = before;
        PInvoke.SetForegroundWindow(MainWindow);
        if (PInvoke.GetForegroundWindow() != MainWindow) Log.Write("black without the focus, only the input hooks protect the program below");
    }

    /// <summary>The pointer shape changes only when the mouse moves, so pretend it did.</summary>
    static void HidePointer()
    {
        Point p;
        if (PInvoke.GetCursorPos(&p)) PInvoke.SetCursorPos(p.X, p.Y);
        PInvoke.SetCursor(Windows.Win32.UI.WindowsAndMessaging.HCURSOR.Null);
    }

    /// <summary>Notices windows that open above the black one.</summary>
    void Watch()
    {
        _current = this;
        if (_hooks.Count > 0) return;
        Add(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND);
        Add(PInvoke.EVENT_OBJECT_SHOW, PInvoke.EVENT_OBJECT_REORDER);

        void Add(uint from, uint to) => _hooks.Add(PInvoke.SetWinEventHook(from, to, HMODULE.Null, &OnWindowEvent, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWindowEvent(HWINEVENTHOOK hook, uint e, HWND window, int objectId, int childId, uint thread, uint time)
    {
        // Many events in a row lead to one check.
        if (_current is { } c && childId == 0) PInvoke.SetTimer(c.Owner, RaiseTimer, RaiseDelayMs, null);
    }

    HWND Owner => owner;

    public void OnRaise()
    {
        PInvoke.KillTimer(owner, RaiseTimer);
        if (_stage != Stage.Black) return;
        for (var i = 0; i < _areas.Count && i < _windows.Count; i++)
        {
            var above = _windows[i].FindAbove();
            if (above.IsNull) continue;
            if (_raised++ == 0) Log.Write($"covering window of class {OverlayWindow.ClassOf(above)}");
            _windows[i].Place(_areas[i]);
        }
        TakeFocusAgain();
    }

    /// <summary>A dialog that opened meanwhile would get the next key.</summary>
    void TakeFocusAgain()
    {
        var now = PInvoke.GetForegroundWindow();
        if (_windows.Exists(w => w.Handle == now)) return;
        if (!now.IsNull) _previous = now;
        PInvoke.SetForegroundWindow(MainWindow);
    }
}
