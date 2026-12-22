using System.Drawing;
using Pixelwright.Core.Protection;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent.Protection;

/// <summary>Darkens the taskbars of the protected displays while the mouse is somewhere else.</summary>
sealed unsafe class TaskbarShade(HWND owner)
{
    public const nuint Timer = 14;
    const uint IntervalMs = 200;
    const int BaseDpi = 96, Near = 40, Thinnest = 8;
    /// <summary>With a resting mouse only every so many rounds look at the windows.</summary>
    const int RestingRounds = 5;
    static readonly string[] ShellPrograms = ["StartMenuExperienceHost.exe", "SearchHost.exe", "SearchApp.exe", "ShellExperienceHost.exe", "ShellHost.exe"];
    static readonly string[] ShellClasses = ["XamlExplorerHostIslandWindow", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow", "MultitaskingViewFrame"];

    readonly TaskbarDimmer _dimmer = new();
    readonly List<OverlayWindow> _shades = [];
    List<Rectangle> _displays = [];
    ProtectionOptions _options = new();
    TimeSpan _delay;
    bool _on, _shellOpen, _used;
    Point _pointer;
    int _round;

    public void Configure(ProtectionOptions options, bool test)
    {
        _options = options;
        _delay = TimeSpan.FromSeconds(test ? 3 : options.TaskbarSeconds);
        foreach (var s in _shades) s.SetAlpha(Alpha);
    }

    int Alpha => 255 * _options.TaskbarDimming / 100;

    public void SetDisplays(List<Rectangle> displays) => _displays = displays;

    /// <summary>Runs only while protection is possible and the displays are neither dimmed nor black.</summary>
    public void Set(bool on)
    {
        on &= _options.TaskbarEnabled && _displays.Count > 0;
        if (on == _on) return;
        _on = on;
        if (on)
        {
            _dimmer.Reset(Clock.Now);
            PInvoke.SetTimer(owner, Timer, IntervalMs, null);
        }
        else
        {
            PInvoke.KillTimer(owner, Timer);
            foreach (var s in _shades) s.Hide();
        }
    }

    /// <summary>The foreground changed: the Start menu, the search or the taskbar itself may be in use.</summary>
    public void ForegroundChanged(HWND window, string? program)
    {
        var name = OverlayWindow.ClassOf(window);
        _shellOpen = ShellClasses.Contains(name) || (name == "Windows.UI.Core.CoreWindow" && ShellPrograms.Contains(program, StringComparer.OrdinalIgnoreCase));
        // The taskbar can keep the focus for hours, so it only counts at the moment it gets it.
        if (_shellOpen || name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") { _used = true; if (_on) Refresh(); }
    }

    public void OnTimer()
    {
        Point p;
        if (!PInvoke.GetCursorPos(&p)) return;
        var rests = p == _pointer;
        _pointer = p;
        if (rests && ++_round % RestingRounds != 0) return;
        Refresh();
    }

    void Refresh()
    {
        var bars = FindBars();
        var near = Near * (int)Math.Max(PInvoke.GetDpiForSystem(), BaseDpi) / BaseDpi;
        var used = _used || _shellOpen || bars.Exists(b => Rectangle.Inflate(b.Bounds, near, near).Contains(_pointer));
        _used = false;
        _dimmer.Update(used, _delay, Clock.Now);
        var count = 0;
        if (_dimmer.Dark)
            foreach (var (bar, bounds) in bars)
            {
                if (!IsExposed(bar, bounds)) continue;
                if (_shades.Count == count) { _shades.Add(new()); _shades[count].SetAlpha(Alpha); }
                var shade = _shades[count++];
                if (shade.Bounds != bounds || !IsAbove(shade.Handle, bar)) shade.Place(bounds);
            }
        for (; count < _shades.Count; count++) { _shades[count].Hide(); _shades[count].Forget(); }
    }

    List<(HWND Window, Rectangle Bounds)> FindBars()
    {
        var result = new List<(HWND, Rectangle)>();
        Add(Find("Shell_TrayWnd", HWND.Null));
        for (var w = Find("Shell_SecondaryTrayWnd", HWND.Null); !w.IsNull && result.Count < 16; w = Find("Shell_SecondaryTrayWnd", w)) Add(w);
        return result;

        static HWND Find(string name, HWND after) { fixed (char* n = name) return PInvoke.FindWindowEx(HWND.Null, after, n, null); }

        void Add(HWND window)
        {
            RECT r;
            if (window.IsNull || !PInvoke.IsWindowVisible(window) || !PInvoke.GetWindowRect(window, &r)) return;
            foreach (var display in _displays)
            {
                // An automatically hidden taskbar lies almost completely outside.
                var part = Rectangle.Intersect((Rectangle)r, display);
                if (part.Width >= Thinnest && part.Height >= Thinnest) { result.Add((window, part)); return; }
            }
        }
    }

    /// <summary>False if something covers the taskbar, for example a program in full screen.</summary>
    static bool IsExposed(HWND bar, Rectangle r)
    {
        // Our shade is transparent for this question.
        var middle = new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
        return PInvoke.GetAncestor(PInvoke.WindowFromPoint(middle), GET_ANCESTOR_FLAGS.GA_ROOT) == bar;
    }

    static bool IsAbove(HWND shade, HWND bar)
    {
        var steps = 0;
        for (var w = PInvoke.GetWindow(bar, GET_WINDOW_CMD.GW_HWNDPREV); !w.IsNull && steps++ < 500; w = PInvoke.GetWindow(w, GET_WINDOW_CMD.GW_HWNDPREV)) if (w == shade) return true;
        return false;
    }
}
