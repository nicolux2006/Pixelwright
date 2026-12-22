using System.Runtime.InteropServices;

namespace Pixelwright.Agent.Shell;

/// <summary>
/// Light or dark popup menus. Windows has no documented way; these uxtheme functions exist only by
/// number, unchanged since Windows 10 1903. If one is missing, menus just stay light.
/// </summary>
static unsafe class MenuTheme
{
    const nint RefreshPolicy = 104, SetPreferredAppMode = 135, FlushMenuThemes = 136;
    const int FollowWindows = 1, Dark = 2, Light = 3;

    static readonly nint Library = NativeLibrary.TryLoad("uxtheme.dll", typeof(MenuTheme).Assembly, DllImportSearchPath.System32, out var l) ? l : 0;

    public static void Apply(string? theme)
    {
        var (refresh, set, flush) = (Find(RefreshPolicy), Find(SetPreferredAppMode), Find(FlushMenuThemes));
        if (refresh == 0 || set == 0 || flush == 0) return;
        ((delegate* unmanaged[Stdcall]<int, int>)set)(theme switch { "dark" => Dark, "light" => Light, _ => FollowWindows });
        ((delegate* unmanaged[Stdcall]<void>)refresh)();
        ((delegate* unmanaged[Stdcall]<void>)flush)();
    }

    static nint Find(nint number) => Library == 0 ? 0 : GetProcAddress(Library, number);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern nint GetProcAddress(nint module, nint number);
}
