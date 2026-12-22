using Pixelwright.Core.Protection;

namespace Pixelwright.Core.Tests;

public class MachineTests
{
    /// <summary>Drives the machine with virtual time the way the agent does.</summary>
    sealed class World
    {
        public TimeSpan Now = TimeSpan.FromHours(5);
        public TimeSpan LastInput;
        public Motion Motion;
        public bool DisplayRequired;
        public ProtectionOptions Options = new();
        public readonly ProtectionMachine Machine;
        public readonly List<(TimeSpan Time, Stage Stage)> Stages = [];
        public int Locks, Probes;
        public TimeSpan ProbeTime = TimeSpan.FromSeconds(3);
        TimeSpan? _timer, _probeEnd;
        int _probe;
        readonly TimeSpan _start;

        public World(ProtectionOptions? options = null)
        {
            Options = options ?? Options;
            (LastInput, _start) = (Now, Now);
            Machine = new(ProtectionTimes.From(Options, false), new(), Now);
            Apply(Machine.SetTimes(ProtectionTimes.From(Options, false), Options.LockOnBlack, Now));
        }

        public Reading Reading => new(LastInput, DisplayRequired);
        public bool HasTimer => _timer is not null;
        public Stage Stage => Machine.Stage;

        public void Apply(IReadOnlyList<Effect> effects)
        {
            foreach (var e in effects)
                switch (e)
                {
                    case SetStage s: Stages.Add((Now - _start, s.Stage)); break;
                    case StartTimer t: _timer = Now + t.Delay; break;
                    case StopTimer: _timer = null; break;
                    case StartProbe p: Probes++; (_probe, _probeEnd) = (p.Id, Now + ProbeTime); break;
                    case CancelProbe: _probeEnd = null; break;
                    case LockSession: Locks++; break;
                }
        }

        public void Run(double minutes)
        {
            var end = Now + TimeSpan.FromMinutes(minutes);
            for (var i = 0; ; i++)
            {
                Assert.True(i < 10_000, "the machine never comes to rest");
                var next = _probeEnd is { } p && !(_timer < p) ? p : _timer;
                if (next is not { } n || n > end) break;
                Now = n;
                if (_probeEnd == n) { _probeEnd = null; Apply(Machine.ProbeFinished(_probe, Motion, Reading, Now)); }
                else { _timer = null; Apply(Machine.TimerElapsed(Reading, Now)); }
            }
            Now = end;
        }

        public void Input() { LastInput = Now; Apply(Machine.UserInput(Now)); }
        public void Set(Func<Conditions, Conditions> change) => Apply(Machine.SetConditions(_conditions = change(_conditions), Now));
        Conditions _conditions = new();
    }

    static double Minute((TimeSpan Time, Stage Stage) s) => s.Time.TotalMinutes;

    [Fact]
    public void Dims_then_turns_black_then_rests()
    {
        var w = new World();
        w.Run(1.9);
        Assert.Equal(Stage.None, w.Stage);
        w.Run(600);
        Assert.Equal([Stage.Dim, Stage.Black], w.Stages.Select(s => s.Stage));
        Assert.InRange(Minute(w.Stages[0]), 2, 2.1);
        Assert.InRange(Minute(w.Stages[1]), 5, 5.2);
        Assert.False(w.HasTimer);
        Assert.Equal(2, w.Probes);
    }

    [Fact]
    public void Input_before_the_first_stage_needs_no_event()
    {
        var w = new World();
        w.Run(1.5);
        w.LastInput = w.Now;
        w.Run(1.9);
        Assert.Empty(w.Stages);
        w.Run(0.3);
        Assert.Equal(Stage.Dim, w.Stage);
    }

    [Theory]
    [InlineData(3, Stage.Dim)]
    [InlineData(9, Stage.Black)]
    public void Input_ends_protection_at_once(double minutes, Stage before)
    {
        var w = new World();
        w.Run(minutes);
        Assert.Equal(before, w.Stage);
        w.Input();
        Assert.Equal(Stage.None, w.Stage);
        w.Run(1.9);
        Assert.Equal(Stage.None, w.Stage);
        w.Run(4);
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void A_wobbling_mouse_does_not_wake()
    {
        var w = new World();
        w.Run(3);
        w.LastInput = w.Now;
        w.Run(3);
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void Input_during_the_look_at_the_picture_wins()
    {
        var w = new World();
        w.Run(2.02);
        Assert.Equal(1, w.Probes);
        w.LastInput = w.Now;
        w.Run(1);
        Assert.Empty(w.Stages);
    }

    [Fact]
    public void Single_stages()
    {
        var black = new World(new() { DimEnabled = false });
        black.Run(10);
        Assert.Equal([Stage.Black], black.Stages.Select(s => s.Stage));
        Assert.InRange(Minute(black.Stages[0]), 5, 5.1);
        var dim = new World(new() { BlackEnabled = false });
        dim.Run(600);
        Assert.Equal([Stage.Dim], dim.Stages.Select(s => s.Stage));
        var none = new World(new() { DimEnabled = false, BlackEnabled = false });
        none.Run(600);
        Assert.Empty(none.Stages);
        Assert.False(none.HasTimer);
    }

    [Fact]
    public void Black_earlier_than_dim_skips_dimming()
    {
        var w = new World(new() { DimSeconds = 600, BlackSeconds = 60 });
        w.Run(20);
        Assert.Equal([Stage.Black], w.Stages.Select(s => s.Stage));
        Assert.InRange(Minute(w.Stages[0]), 1, 1.1);
    }

    [Fact]
    public void Video_prevents_dimming_until_it_ends()
    {
        var w = new World { Motion = Motion.Strong };
        w.Run(180);
        Assert.Empty(w.Stages);
        Assert.Equal(Obstacle.Video, w.Machine.Obstacle);
        w.Motion = Motion.None;
        w.Run(8);
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void Little_motion_counts_only_together_with_a_request()
    {
        var log = new World { Motion = Motion.Weak };
        log.Run(6);
        Assert.Equal(Stage.Black, log.Stage);
        var video = new World { Motion = Motion.Weak, DisplayRequired = true };
        video.Run(180);
        Assert.Empty(video.Stages);
    }

    [Fact]
    public void Video_starting_while_dimmed_brings_the_picture_back()
    {
        var w = new World();
        w.Run(3);
        w.Motion = Motion.Strong;
        w.Run(3);
        Assert.Equal(Stage.None, w.Stage);
    }

    [Fact]
    public void Still_picture_kept_awake_is_protected_after_the_maximum()
    {
        var w = new World { DisplayRequired = true };
        w.Run(29);
        Assert.Empty(w.Stages);
        Assert.Equal(Obstacle.KeptAwake, w.Machine.Obstacle);
        w.Run(600);
        Assert.Equal([Stage.Dim, Stage.Black], w.Stages.Select(s => s.Stage));
        Assert.InRange(Minute(w.Stages[0]), 30, 30.2);
        Assert.InRange(Minute(w.Stages[1]), 33, 33.3);
    }

    [Fact]
    public void Paused_video_is_protected_after_the_maximum()
    {
        var w = new World { DisplayRequired = true, Motion = Motion.Strong };
        w.Run(60);
        w.Motion = Motion.None;
        w.Run(40);
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void Released_request_is_noticed_soon()
    {
        var w = new World { DisplayRequired = true };
        w.Run(10);
        w.DisplayRequired = false;
        w.Run(2.2);
        Assert.Equal(Stage.Dim, w.Stage);
    }

    [Fact]
    public void Pause_ends_by_itself_and_waits_the_whole_time_again()
    {
        var w = new World();
        w.Run(3);
        w.Apply(w.Machine.Pause(TimeSpan.FromMinutes(30), w.Now));
        Assert.Equal(Stage.None, w.Stage);
        w.Run(29.9);
        Assert.Equal(Obstacle.Paused, w.Machine.Obstacle);
        w.Run(2);
        Assert.False(w.Machine.Paused);
        Assert.Equal(Stage.None, w.Stage);
        w.Run(4);
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void Pause_until_restart_has_no_timer()
    {
        var w = new World();
        w.Apply(w.Machine.Pause(null, w.Now));
        w.Run(6000);
        Assert.Empty(w.Stages);
        Assert.False(w.HasTimer);
        w.Apply(w.Machine.Unpause(w.Now));
        w.Run(6);
        Assert.Equal(Stage.Black, w.Stage);
    }

    public static TheoryData<string, Obstacle> Obstacles => new()
    {
        { "off", Obstacle.Off }, { "remote", Obstacle.Remote }, { "locked", Obstacle.Locked },
        { "display", Obstacle.NoDisplay }, { "exception", Obstacle.Exception },
    };

    static Conditions Hinder(Conditions c, string what, bool on) => what switch
    {
        "off" => c with { Enabled = !on },
        "remote" => c with { Remote = on },
        "locked" => c with { Locked = on },
        "display" => c with { HasDisplay = !on },
        _ => c with { Exception = on ? "game.exe" : null },
    };

    [Theory, MemberData(nameof(Obstacles))]
    public void Obstacles_end_protection_and_the_time_starts_again(string what, Obstacle expected)
    {
        var w = new World();
        w.Run(6);
        w.Set(c => Hinder(c, what, true));
        Assert.Equal(Stage.None, w.Stage);
        Assert.Equal(expected, w.Machine.Obstacle);
        w.Run(600);
        Assert.Equal(Stage.None, w.Stage);
        Assert.False(w.HasTimer);
        w.Set(c => Hinder(c, what, false));
        w.Run(1.9);
        Assert.Equal(Stage.None, w.Stage);
        w.Run(4);
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void Obstacle_during_the_look_cancels_it()
    {
        var w = new World();
        w.Run(2.01);
        w.Set(c => c with { Locked = true });
        w.Run(10);
        Assert.Empty(w.Stages);
        w.Set(c => c with { Locked = false });
        w.Run(6);
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void Another_display_does_not_wake()
    {
        var w = new World();
        w.Run(6);
        w.Set(c => c with { HasDisplay = true });
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("off")]
    [InlineData("exception")]
    public void Black_on_request_works_always_and_ends_with_input(string what)
    {
        var w = new World { DisplayRequired = true, Motion = Motion.Strong };
        if (what != "nothing") w.Set(c => Hinder(c, what, true));
        w.Apply(w.Machine.BlackNow(w.Now));
        w.Run(600);
        Assert.Equal(Stage.Black, w.Stage);
        w.Input();
        Assert.Equal(Stage.None, w.Stage);
    }

    [Fact]
    public void Black_on_request_works_while_paused_and_keeps_the_pause()
    {
        var w = new World();
        w.Apply(w.Machine.Pause(TimeSpan.FromMinutes(30), w.Now));
        w.Apply(w.Machine.BlackNow(w.Now));
        w.Run(5);
        Assert.Equal(Stage.Black, w.Stage);
        w.Input();
        Assert.True(w.Machine.Paused);
    }

    [Fact]
    public void Pause_running_out_does_not_end_requested_black()
    {
        var w = new World();
        w.Apply(w.Machine.Pause(TimeSpan.FromMinutes(1), w.Now));
        w.Apply(w.Machine.BlackNow(w.Now));
        w.Run(60);
        Assert.Equal([Stage.Black], w.Stages.Select(s => s.Stage));
    }

    [Fact]
    public void Locks_only_if_wanted_and_only_once()
    {
        var w = new World();
        w.Run(60);
        Assert.Equal(0, w.Locks);
        w = new World(new() { LockOnBlack = true });
        w.Run(60);
        Assert.Equal(1, w.Locks);
    }

    [Fact]
    public void Resume_starts_the_time_again_but_black_stays()
    {
        var w = new World();
        w.Run(1.9);
        w.Now += TimeSpan.FromHours(8);
        w.Apply(w.Machine.Resumed(w.Now));
        w.Run(1.9);
        Assert.Equal(Stage.None, w.Stage);
        w.Run(4);
        w.Apply(w.Machine.Resumed(w.Now));
        Assert.Equal(Stage.Black, w.Stage);
    }

    [Fact]
    public void Battery_has_its_own_times_if_wanted()
    {
        var o = new ProtectionOptions();
        Assert.Equal(ProtectionTimes.From(o, false), ProtectionTimes.From(o, true));
        o = o with { BatteryTimes = true };
        Assert.Equal(TimeSpan.FromSeconds(120), ProtectionTimes.From(o, true).Black);
        Assert.Equal(TimeSpan.FromSeconds(300), ProtectionTimes.From(o, false).Black);
    }

    [Fact]
    public void Shorter_times_apply_at_once()
    {
        var w = new World();
        w.Run(1);
        w.Apply(w.Machine.SetTimes(ProtectionTimes.From(new() { DimSeconds = 30 }, false), false, w.Now));
        w.Run(0.1);
        Assert.Equal(Stage.Dim, w.Stage);
    }
}
