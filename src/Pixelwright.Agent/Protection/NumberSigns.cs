using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent.Protection;

/// <summary>Shows on every display its number for a few seconds, so the user can tell them apart.</summary>
sealed unsafe class NumberSigns(HWND owner)
{
    public const nuint Timer = 40;
    const string ClassName = "PixelwrightNumber";
    const uint ShownMs = 4000, White = 0xFFFFFF, Background = 0x2B2320;
    static readonly Dictionary<nint, int> Numbers = [];
    static bool _registered;

    public void Show(IEnumerable<Display> displays)
    {
        Hide();
        var instance = (HINSTANCE)(nint)PInvoke.GetModuleHandle((PCWSTR)null);
        fixed (char* className = ClassName)
        {
            if (!_registered)
            {
                var c = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WndProc, hInstance = instance, lpszClassName = className, hbrBackground = PInvoke.CreateSolidBrush((COLORREF)Background) };
                if (PInvoke.RegisterClassEx(&c) == 0) throw new InvalidOperationException("RegisterClassEx failed");
                _registered = true;
            }
            foreach (var d in displays)
            {
                int size = d.Bounds.Height / 5, margin = size / 5;
                var window = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE, className, null, WINDOW_STYLE.WS_POPUP,
                    d.Bounds.Left + margin, d.Bounds.Bottom - size - margin, size, size, HWND.Null, HMENU.Null, instance, null);
                if (window.IsNull) continue;
                Numbers[window] = d.Number;
                PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            }
        }
        PInvoke.SetTimer(owner, Timer, ShownMs, null);
    }

    public void Hide()
    {
        PInvoke.KillTimer(owner, Timer);
        foreach (var window in Numbers.Keys) PInvoke.DestroyWindow((HWND)window);
        Numbers.Clear();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT WndProc(HWND window, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == PInvoke.WM_DPICHANGED) return default;
        if (message != PInvoke.WM_PAINT) return PInvoke.DefWindowProc(window, message, wParam, lParam);
        PAINTSTRUCT paint;
        RECT area;
        var dc = PInvoke.BeginPaint(window, &paint);
        PInvoke.GetClientRect(window, &area);
        fixed (char* face = "Segoe UI")
        fixed (char* text = Numbers.GetValueOrDefault(window).ToString())
        {
            var font = PInvoke.CreateFont(-area.bottom * 2 / 3, 0, 0, 0, 600, 0, 0, 0, default, default, default, FONT_QUALITY.ANTIALIASED_QUALITY, 0, face);
            var before = PInvoke.SelectObject(dc, (HGDIOBJ)(nint)font.Value);
            PInvoke.SetBkMode(dc, BACKGROUND_MODE.TRANSPARENT);
            PInvoke.SetTextColor(dc, (COLORREF)White);
            PInvoke.DrawText(dc, text, -1, &area, DRAW_TEXT_FORMAT.DT_CENTER | DRAW_TEXT_FORMAT.DT_VCENTER | DRAW_TEXT_FORMAT.DT_SINGLELINE);
            PInvoke.SelectObject(dc, before);
            PInvoke.DeleteObject((HGDIOBJ)(nint)font.Value);
        }
        PInvoke.EndPaint(window, &paint);
        return default;
    }
}
