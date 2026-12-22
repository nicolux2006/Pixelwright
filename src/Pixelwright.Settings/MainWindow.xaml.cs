using System.Runtime.InteropServices;
using Pixelwright.Core;
using Pixelwright.Core.Ipc;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Pixelwright.Settings;

/// <summary>Something that shows the agent's state.</summary>
interface IStateView
{
    void Apply(PipeState state);
}

public sealed partial class MainWindow : Window
{
    const int Width = 1000, Height = 720, MinWidth = 520, MinHeight = 480;
    bool? _german;
    int _activate = -1;

    /// <summary>The window came back to the front, for example from the Windows settings.</summary>
    public static event Action? Returned;
    public static Microsoft.UI.WindowId Id { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleArea);
        Id = AppWindow.Id;
        // Lets the test take pictures in both themes without touching the Windows settings.
        if (InstanceName.DataFolder is not null && Enum.TryParse<ElementTheme>(Environment.GetEnvironmentVariable("PIXELWRIGHT_THEME"), out var theme))
        {
            Root.RequestedTheme = theme;
            AppWindow.TitleBar.PreferredTheme = theme == ElementTheme.Light ? TitleBarTheme.Light : TitleBarTheme.Dark;
        }
        Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) Returned?.Invoke(); };
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "app.ico"));
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        // Sizes of AppWindow are pixels.
        var scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        int w = Math.Min((int)(Width * scale), area.Width), h = Math.Min((int)(Height * scale), area.Height);
        AppWindow.MoveAndResize(new(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        if (AppWindow.Presenter is OverlappedPresenter p)
            (p.PreferredMinimumWidth, p.PreferredMinimumHeight) = (Math.Min((int)(MinWidth * scale), area.Width), Math.Min((int)(MinHeight * scale), area.Height));
    }

    public void Apply(PipeState state)
    {
        var languageChanged = _german is { } g && g != S.German;
        _german = S.German;
        if (state.ShowSetup)
        {
            if (Host.Content is not SetupView || languageChanged) Host.Content = new SetupView(state);
        }
        else if (Host.Content is not ShellView shell) Host.Content = new ShellView("overview");
        else if (languageChanged) Host.Content = new ShellView(shell.CurrentPage);
        ((IStateView)Host.Content).Apply(state);

        if (_activate >= 0 && state.Activate != _activate)
        {
            if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
            SetForegroundWindow(WindowNative.GetWindowHandle(this));
        }
        _activate = state.Activate;
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}
