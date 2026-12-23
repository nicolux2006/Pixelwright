using Pixelwright.Core.Protection;
using Pixelwright.Core.Settings;

namespace Pixelwright.Core.Tests;

public class MotionTests
{
    const int Width = 240, Height = 135; // 1920 x 1080
    static byte[] Picture() => [.. Enumerable.Range(0, Width * Height).Select(i => (byte)(i * 7))];

    /// <summary>Area in pixels in which a share of all samples changes in every "every"th interval.</summary>
    static Motion Look(int w, int h, double share, int every = 1)
    {
        var random = new Random(1);
        var analyzer = new MotionAnalyzer(Width, Height);
        var picture = Picture();
        analyzer.Add(picture, 6);
        for (var i = 0; i < 6; i++)
        {
            picture = [.. picture];
            if (i % every == 0)
                for (var y = 20; y < 20 + h / MotionAnalyzer.Step; y++)
                    for (var x = 20; x < 20 + w / MotionAnalyzer.Step; x++)
                        if (random.NextDouble() < share) picture[y * Width + x] += 60;
            analyzer.Add(picture, 6);
        }
        return analyzer.Result;
    }

    [Theory]
    [InlineData(1200, 700, 0.8, 1, Motion.Strong)]  // video
    [InlineData(480, 270, 0.6, 1, Motion.Strong)]   // small video
    [InlineData(1200, 700, 0.12, 1, Motion.Weak)]   // talking head, scrolling text
    [InlineData(1400, 24, 1, 1, Motion.None)]       // progress bar
    [InlineData(300, 120, 1, 2, Motion.None)]       // clock, once a second
    [InlineData(8, 24, 1, 1, Motion.None)]          // cursor
    [InlineData(100, 100, 1, 1, Motion.None)]       // spinner
    public void Tells_video_from_small_changes(int w, int h, double share, int every, Motion expected) => Assert.Equal(expected, Look(w, h, share, every));

    [Fact]
    public void Nothing_changed()
    {
        var a = new MotionAnalyzer(Width, Height);
        a.Add(Picture(), 6);
        for (var i = 0; i < 6; i++) a.Add(null, 6);
        Assert.Equal(Motion.None, a.Result);
        Assert.Equal(Motion.None, new MotionAnalyzer(Width, Height).Result);
    }
}

public class SmallLogicTests
{
    static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public void Taskbar_gets_dark_after_the_delay_and_bright_at_once()
    {
        var t = new TaskbarDimmer();
        t.Reset(S(100));
        Assert.False(t.Update(false, S(10), S(109)));
        Assert.True(t.Update(false, S(10), S(110)));
        Assert.True(t.Dark);
        Assert.True(t.Update(true, S(10), S(111)));
        Assert.False(t.Dark);
        Assert.False(t.Update(false, S(10), S(120)));
        Assert.True(t.Update(false, S(10), S(121)));
    }

    [Fact]
    public void Wobble_is_ignored_movement_is_not()
    {
        var p = new PointerFilter(12);
        for (var i = 0; i < 50; i++) Assert.False(p.Moved(i % 2 == 0 ? 3 : -3, 1 - i % 3, S(i * 0.02)));
        Assert.False(p.Moved(5, 0, S(10)));
        Assert.False(p.Moved(5, 0, S(20)));
        Assert.False(p.Moved(5, 0, S(30)));
        Assert.True(p.Moved(8, 0, S(30.1)));
    }

    [Fact]
    public void Statistics_start_again_every_day()
    {
        var s = new Statistics();
        var day = new DateOnly(2026, 12, 23);
        s.Add(S(50), day);
        s.Add(S(10), day);
        Assert.Equal(60, s.Today(day));
        s.Add(S(5), day.AddDays(1));
        Assert.Equal((5, 0, 65), (s.Today(day.AddDays(1)), s.Today(day), s.TotalSeconds));
        Assert.Equal(0, new Statistics { TotalSeconds = double.NaN, TodaySeconds = -3 }.Normalize().TotalSeconds);
    }
}

public sealed class SettingsTests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("pixelwright-test").FullName;
    string Path => System.IO.Path.Combine(_folder, "settings.json");
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Survives_a_round_trip()
    {
        var store = new SettingsStore(Path);
        var s = store.Load();
        Assert.False(s.SetupDone);
        s.SetupDone = true;
        s.Protection = s.Protection with { DimSeconds = 77, LockOnBlack = true };
        s.BlackHotkey = new(Hotkey.Control | Hotkey.Alt, 'B');
        s.Displays.Add(new("SAM7454-1", "Odyssey", false, true));
        store.Save(s);
        var r = store.Load();
        Assert.Equal((s.Protection, s.BlackHotkey, true), (r.Protection, r.BlackHotkey, r.SetupDone));
        Assert.True(r.IsProtected("SAM7454-1", false));
    }

    [Fact]
    public void Missing_values_get_their_defaults()
    {
        File.WriteAllText(Path, """{"setupDone":true,"protection":{"dimSeconds":60}}""");
        var s = new SettingsStore(Path).Load();
        Assert.Equal(new ProtectionOptions { DimSeconds = 60 }, s.Protection);
        Assert.True(s.AutoUpdate);
    }

    [Fact]
    public void Nonsense_is_corrected()
    {
        File.WriteAllText(Path, """
            {"language":"xx","protection":{"dimSeconds":-5,"blackSeconds":99999999,"dimBrightness":0,"maxHoldMinutes":0},
             "blackHotkey":{"modifiers":4,"key":65},"displays":[null,{"id":""}],"exceptions":["C:\\Games\\Game.exe","game","a|b",null," "]}
            """);
        var s = new SettingsStore(Path).Load();
        Assert.Null(s.Language);
        Assert.Null(s.BlackHotkey);
        Assert.Empty(s.Displays);
        Assert.Equal(["Game.exe"], s.Exceptions);
        Assert.Equal((ProtectionOptions.MinSeconds, ProtectionOptions.MaxSeconds, 5, 1), (s.Protection.DimSeconds, s.Protection.BlackSeconds, s.Protection.DimBrightness, s.Protection.MaxHoldMinutes));
    }

    [Fact]
    public void Damaged_file_is_kept_and_does_not_ask_for_the_setup_again()
    {
        File.WriteAllText(Path, "{ broken");
        Assert.True(new SettingsStore(Path).Load().SetupDone);
        Assert.True(File.Exists(Path + ".broken"));
    }

    [Fact]
    public void New_displays_are_protected_only_if_built_in()
    {
        var s = new AppSettings();
        Assert.True(s.IsProtected("x", builtIn: true));
        Assert.False(s.IsProtected("x", builtIn: false));
    }
}

public class BusyFileTests
{
    [Fact]
    public void Saving_waits_for_a_program_that_reads_the_file()
    {
        var folder = Directory.CreateTempSubdirectory("pixelwright-");
        try
        {
            var path = Path.Combine(folder.FullName, "settings.json");
            var store = new SettingsStore(path);
            store.Save(new() { AutoUpdate = true });
            var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var release = new Thread(() => { Thread.Sleep(60); reader.Dispose(); });
            release.Start();
            store.Save(new() { AutoUpdate = false });
            release.Join();
            Assert.False(store.Load().AutoUpdate);
        }
        finally { folder.Delete(recursive: true); }
    }
}
