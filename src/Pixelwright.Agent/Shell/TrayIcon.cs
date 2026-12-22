using System.Buffers.Binary;
using System.Drawing;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent.Shell;

sealed unsafe class TrayIcon(HWND window, uint callbackMessage) : IDisposable
{
    const uint IconId = 1;
    HICON _icon;
    string _iconName = "";
    string _tip = "";
    bool _active, _added;

    /// <summary>Creates the icon again after Explorer restarted.</summary>
    public void Recreate()
    {
        _added = false;
        Update(_active, _tip);
    }

    public void Update(bool active, string tip)
    {
        (_active, _tip) = (active, tip);
        LoadIcon();
        var data = NewData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_TIP | NOTIFY_ICON_DATA_FLAGS.NIF_SHOWTIP;
        data.uCallbackMessage = callbackMessage;
        data.hIcon = _icon;
        Copy(tip, data.szTip.AsSpan());
        if (_added && PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, &data)) return;
        // Fails while there is no taskbar; TaskbarCreated brings us back here.
        _added = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, &data);
        if (!_added) return;
        data.Anonymous.uVersion = PInvoke.NOTIFYICON_VERSION_4;
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_SETVERSION, &data);
    }

    public void Notify(string title, string text)
    {
        var data = NewData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_INFO;
        data.dwInfoFlags = NOTIFY_ICON_INFOTIP_FLAGS.NIIF_INFO | NOTIFY_ICON_INFOTIP_FLAGS.NIIF_RESPECT_QUIET_TIME;
        Copy(title, data.szInfoTitle.AsSpan());
        Copy(text, data.szInfo.AsSpan());
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, &data);
    }

    NOTIFYICONDATAW NewData() => new() { cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = window, uID = IconId };

    static void Copy(string text, Span<char> target)
    {
        target.Clear();
        text.AsSpan(0, Math.Min(text.Length, target.Length - 1)).CopyTo(target);
    }

    void LoadIcon()
    {
        var light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is 1;
        var size = PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXSMICON, PInvoke.GetDpiForSystem());
        var name = $"tray-{(_active ? "active" : "paused")}-{(light ? "light" : "dark")}.ico";
        if (_iconName == name + size) return;
        var old = _icon;
        _icon = IconFile.Load(name, size);
        _iconName = name + size;
        if (!old.IsNull) PInvoke.DestroyIcon(old);
    }

    public void Dispose()
    {
        var data = NewData();
        if (_added) PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, &data);
        if (!_icon.IsNull) PInvoke.DestroyIcon(_icon);
        _added = false;
    }
}

static unsafe class IconFile
{
    /// <summary>Loads the image of an embedded .ico that fits the size best.</summary>
    public static HICON Load(string name, int size)
    {
        using var stream = typeof(IconFile).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        var ico = new byte[stream.Length];
        stream.ReadExactly(ico);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4));
        int best = 6, bestWidth = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = 6 + 16 * i;
            var width = ico[entry] == 0 ? 256 : ico[entry];
            // Smallest image that is large enough, otherwise the largest one.
            if (bestWidth == 0 || (width >= size ? bestWidth < size || width < bestWidth : width > bestWidth)) (best, bestWidth) = (entry, width);
        }
        var length = BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(best + 8));
        var offset = BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(best + 12));
        fixed (byte* bits = ico.AsSpan(offset, length))
            return PInvoke.CreateIconFromResourceEx(bits, (uint)length, true, 0x00030000, size, size, 0);
    }
}

sealed record MenuEntry(string? Text, Action? Invoke = null, bool Default = false, IReadOnlyList<MenuEntry>? Children = null);

static unsafe class PopupMenu
{
    // TPM_RETURNCMD and TPM_RIGHTBUTTON
    const uint ReturnCommand = 0x0100, RightButton = 0x0002;

    /// <summary>Shows the menu at the cursor and runs the chosen action. A null text is a separator.</summary>
    public static void Show(HWND owner, IReadOnlyList<MenuEntry> entries)
    {
        var actions = new List<Action?>();
        var menu = Build(entries, actions);
        try
        {
            Point p;
            PInvoke.GetCursorPos(&p);
            // Without this the menu would not close when clicking elsewhere.
            PInvoke.SetForegroundWindow(owner);
            var chosen = (int)PInvoke.TrackPopupMenuEx(menu, ReturnCommand | RightButton, p.X, p.Y, owner, null);
            PInvoke.PostMessage(owner, PInvoke.WM_NULL, 0, 0);
            if (chosen > 0) actions[chosen - 1]?.Invoke();
        }
        // Also destroys the submenus.
        finally { PInvoke.DestroyMenu(menu); }
    }

    static HMENU Build(IReadOnlyList<MenuEntry> entries, List<Action?> actions)
    {
        var menu = PInvoke.CreatePopupMenu();
        foreach (var e in entries)
        {
            actions.Add(e.Invoke);
            var id = (nuint)actions.Count;
            var flags = e.Text is null ? MENU_ITEM_FLAGS.MF_SEPARATOR : e.Invoke is null && e.Children is null ? MENU_ITEM_FLAGS.MF_GRAYED : 0;
            if (e.Children is { } children) (flags, id) = (MENU_ITEM_FLAGS.MF_POPUP, (nuint)(nint)Build(children, actions).Value);
            fixed (char* text = e.Text?.Replace("&", "&&")) PInvoke.AppendMenu(menu, flags, id, text);
            if (e.Default) PInvoke.SetMenuDefaultItem(menu, (uint)id, 0);
        }
        return menu;
    }
}
