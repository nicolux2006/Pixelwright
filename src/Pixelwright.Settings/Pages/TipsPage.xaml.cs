using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Pixelwright.Core.Ipc;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pixelwright.Settings.Pages;

/// <summary>Shows Windows settings that help an OLED and opens them. Changes nothing.</summary>
public sealed partial class TipsPage : UserControl, IStateView
{
    public TipsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { MainWindow.Returned += Refresh; Refresh(); };
        Unloaded += (_, _) => MainWindow.Returned -= Refresh;
    }

    public void Apply(PipeState s) { }

    async void Refresh()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            DarkModeCard.Description = S.DarkModeState(key?.GetValue("AppsUseLightTheme") is 0, key?.GetValue("SystemUsesLightTheme") is 0);
        AutoHideCard.Description = S.AutoHideState(TaskbarHides());
        WallpaperCard.Description = S.WallpaperState(await WallpaperBrightness());
    }

    static unsafe bool TaskbarHides()
    {
        const uint getState = 4;
        const nuint autoHide = 1;
        var data = new AppBarData { Size = (uint)sizeof(AppBarData) };
        return (SHAppBarMessage(getState, &data) & autoHide) != 0;
    }

    /// <summary>Average brightness in percent, or null.</summary>
    static async Task<int?> WallpaperBrightness()
    {
        const uint edge = 32;
        // Without a picture the desktop shows a plain color.
        using (var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
            if (desktop?.GetValue("WallPaper") is not string { Length: > 0 })
            {
                using var colors = Registry.CurrentUser.OpenSubKey(@"Control Panel\Colors");
                var rgb = ((colors?.GetValue("Background") as string) ?? "0 0 0").Split(' ').Select(p => int.TryParse(p, CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray();
                return rgb.Length == 3 ? Percent(rgb[0], rgb[1], rgb[2]) : null;
            }
        // The copy Windows shows, also for slideshows and Spotlight.
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream)) { writer.WriteBytes(bytes); await writer.StoreAsync(); writer.DetachStream(); }
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Ignore,
                new BitmapTransform { ScaledWidth = edge, ScaledHeight = edge, InterpolationMode = BitmapInterpolationMode.Fant }, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var data = pixels.DetachPixelData();
            double r = 0, g = 0, b = 0;
            for (var i = 0; i + 3 < data.Length; i += 4) { r += data[i]; g += data[i + 1]; b += data[i + 2]; }
            var count = data.Length / 4;
            return count == 0 ? null : Percent(r / count, g / count, b / count);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or ArgumentException) { return null; }
    }

    static int Percent(double r, double g, double b) => (int)Math.Round((0.299 * r + 0.587 * g + 0.114 * b) / 2.55);

    static void Open(string page) => Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();
    void OnDarkMode(object sender, RoutedEventArgs e) => Open("ms-settings:colors");
    void OnAutoHide(object sender, RoutedEventArgs e) => Open("ms-settings:taskbar");
    void OnWallpaper(object sender, RoutedEventArgs e) => Open("ms-settings:personalization-background");

    [StructLayout(LayoutKind.Sequential)]
    struct AppBarData
    {
        public uint Size;
        public nint Window;
        public uint Message, Edge;
        public int Left, Top, Right, Bottom;
        public nint Data;
    }

    [LibraryImport("shell32.dll")]
    private static unsafe partial nuint SHAppBarMessage(uint message, AppBarData* data);
}
