using System.Diagnostics;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Pixelwright.Agent.Protection;
using Pixelwright.Agent.Shell;
using Pixelwright.Core;
using Pixelwright.Core.Ipc;
using Pixelwright.Core.Protection;
using Pixelwright.Core.Settings;
using Pixelwright.Core.Updates;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Pixelwright.Agent;

/// <summary>Connects Windows with the state machine and shows tray icon and menu.</summary>
sealed unsafe class AgentApp
{
    public static readonly string WindowName = "Pixelwright" + InstanceName.Suffix;
    /// <summary>Sent by a second instance.</summary>
    public static readonly uint OpenSettingsMessage = PInvoke.RegisterWindowMessage("PixelwrightOpenSettings");

    const uint TrayMessage = PInvoke.WM_APP + 2, KeySelect = PInvoke.NIN_SELECT + 1, AnyProcess = uint.MaxValue;
    const nuint ProtectionTimer = 1, DisplayTimer = 2, EvidenceTimer = 3, PreviewTimer = 4, UpdateTimer = 5;
    const int HotkeyId = 1;
    static readonly TimeSpan DisplaySettle = TimeSpan.FromMilliseconds(700), EvidenceInterval = TimeSpan.FromMinutes(1), PreviewStep = TimeSpan.FromSeconds(3),
        UpdateInterval = TimeSpan.FromDays(1), InstallRetry = TimeSpan.FromMinutes(15);

    static AgentApp? _instance;
    readonly StartOptions _start;
    readonly SettingsStore _store = new(Path.Combine(Log.Folder, "settings.json"));
    readonly StatisticsStore _statisticsStore = new(Path.Combine(Log.Folder, "statistics.json"));
    readonly Statistics _statistics;
    readonly MessageWindow _window;
    readonly TrayIcon _tray;
    readonly SettingsPipe _pipe;
    readonly ProtectionMachine _machine;
    readonly Curtain _curtain;
    readonly InputGuard _guard;
    readonly Rescue _rescue;
    readonly TaskbarShade _taskbar;
    readonly NumberSigns _signs;
    readonly AppSettings _settings;
    readonly uint _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
    List<Display> _displays = [];
    Conditions _conditions = new();
    Process? _probe;
    TimeSpan? _blackSince;
    string? _foreground;
    Action _onBalloonClick = () => { };
    int _activate, _previewStep;
    UpdatePhase _update;
    Version? _updateVersion, _announced;
    bool _showSetup, _hotkeyTaken, _locked, _onBattery;

    public AgentApp(StartOptions start)
    {
        _instance = this;
        _start = start;
        _settings = _store.Load();
        _statistics = _statisticsStore.Load();
        Strings.SetLanguage(_settings.Language);
        MenuTheme.Apply(_settings.Theme);
        _window = new MessageWindow(WindowName, OnMessage);
        _tray = new TrayIcon(_window.Handle, TrayMessage);
        _pipe = new SettingsPipe(r => _window.Post(() => OnRequest(r)), () => _window.Post(SendState), () => _window.Post(() => _showSetup = false));
        _onBattery = Clock.OnBattery;
        _machine = new ProtectionMachine(Times, _conditions, Clock.Now);
        _curtain = new Curtain(_window.Handle);
        _guard = new InputGuard(_window.Handle, () => _window.Post(() => Wake("input")));
        _rescue = new Rescue(_window.Handle, _guard, () => _window.Post(() => Wake("rescue")));
        _taskbar = new TaskbarShade(_window.Handle);
        _signs = new NumberSigns(_window.Handle);
        OverlayWindow.InputReceived = _guard.OnWindowInput;
    }

    ProtectionTimes Times => _start.TestTimings ? ProtectionTimes.Test(_settings.Protection) : ProtectionTimes.From(_settings.Protection, _onBattery);

    public void Run()
    {
        ShowStatus();
        Log.Write($"started, version {Version}{(_start.TestTimings ? ", test timings" : "")}{(_start.Restarted ? ", after a rescue" : "")}");
        Guard("autostart", Autostart.RepairPath);
        PInvoke.WTSRegisterSessionNotification(_window.Handle, 0);
        var suspend = PInvoke.RegisterSuspendResumeNotification((HANDLE)(nint)_window.Handle.Value, REGISTER_NOTIFICATION_FLAGS.DEVICE_NOTIFY_WINDOW_HANDLE);
        var foreground = PInvoke.SetWinEventHook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND, HMODULE.Null, &OnForeground, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);
        RegisterHotkey();
        _taskbar.Configure(_settings.Protection, _start.TestTimings);
        ReadDisplays();
        ForegroundChanged(PInvoke.GetForegroundWindow());
        Apply(_machine.SetTimes(Times, _settings.Protection.LockOnBlack, Clock.Now));
        if (_start.Black && _settings.SetupDone) Apply(_machine.BlackNow(Clock.Now));
        if (!_start.Background) OpenSettings();
        // Runs only when messages are handled, so it proves more than a started process.
        _window.Post(Updater.MarkStarted);
        ReadStoredUpdate();
        ScheduleUpdate(Updater.FirstCheck);
        MessageWindow.RunLoop();

        FinishBlack();
        _curtain.Hide();
        _guard.Unhook();
        _tray.Dispose();
        PInvoke.UnhookWinEvent(foreground);
        PInvoke.UnregisterSuspendResumeNotification(suspend);
        PInvoke.WTSUnRegisterSessionNotification(_window.Handle);
        Log.Write("exit");
    }

    static string Version => Updater.Current.ToString(3);

    // --- state machine

    void Apply(IReadOnlyList<Effect> effects)
    {
        foreach (var effect in effects)
            switch (effect)
            {
                case StartTimer t: PInvoke.SetTimer(_window.Handle, ProtectionTimer, (uint)Math.Clamp(Math.Ceiling(t.Delay.TotalMilliseconds), 10, int.MaxValue), null); break;
                case StopTimer: PInvoke.KillTimer(_window.Handle, ProtectionTimer); break;
                case StartProbe p: StartProbe(p.Id); break;
                case CancelProbe: EndProbe(); break;
                case SetStage s: SetStage(s.Stage); break;
                case LockSession:
                    Log.Write("locking");
                    if (!PInvoke.LockWorkStation()) Log.Write("locking failed");
                    break;
            }
        _taskbar.Set(_machine.Stage == Stage.None && _machine.Obstacle is not (Obstacle.Off or Obstacle.Paused or Obstacle.Remote or Obstacle.Locked or Obstacle.NoDisplay or Obstacle.Exception));
        ShowStatus();
    }

    void SetStage(Stage stage)
    {
        Log.Write($"stage {stage}");
        FinishBlack();
        // Catch input first: between the two steps nothing may slip through to the program below.
        if (stage != Stage.None) _guard.Set(stage);
        _curtain.Show(stage, _settings.Protection.DimBrightness);
        if (stage == Stage.None) _guard.Set(stage);
        _rescue.Set(stage == Stage.Black);
        if (stage == Stage.Black)
        {
            _blackSince = Clock.Now;
            if (_start.Evidence) PInvoke.SetTimer(_window.Handle, EvidenceTimer, (uint)(_start.TestTimings ? 3000 : EvidenceInterval.TotalMilliseconds), null);
            if (_start.TestHang) _window.Post(() => { Log.Write("test: hanging now"); while (true) Thread.Sleep(1000); });
        }
        else PInvoke.KillTimer(_window.Handle, EvidenceTimer);
    }

    void Wake(string reason)
    {
        if (_previewStep != 0) { EndPreview(); return; }
        if (_machine.Stage == Stage.None) return;
        var noticed = Clock.LastInput;
        Apply(_machine.UserInput(Clock.Now));
        Log.Write($"awake after {reason}, {(Clock.Now - noticed).TotalMilliseconds:0} ms after the last input");
    }

    void FinishBlack()
    {
        if (_blackSince is not { } since) return;
        _blackSince = null;
        _statistics.Add(Clock.Now - since, DateOnly.FromDateTime(DateTime.Now));
        Log.Write($"was black for {(Clock.Now - since).TotalSeconds:0} s");
        Guard("saving the statistics", () => _statisticsStore.Save(_statistics));
    }

    void StartProbe(int id)
    {
        EndProbe();
        var areas = ProtectedAreas();
        var brightness = _machine.Stage == Stage.Dim ? _settings.Protection.DimBrightness : 100;
        Process? process = null;
        Guard("looking at the picture", () => process = MotionProbe.Start(brightness, areas, motion => _window.Post(() =>
        {
            var reading = Clock.Read();
            Log.Write($"picture: motion {motion}, display kept on: {reading.DisplayRequired}, idle {(Clock.Now - reading.LastInput).TotalSeconds:0} s");
            Apply(_machine.ProbeFinished(id, motion, reading, Clock.Now));
        })));
        _probe = process;
        // Without an answer protection would never start.
        if (process is null) _window.Post(() => Apply(_machine.ProbeFinished(id, Motion.None, Clock.Read(), Clock.Now)));
    }

    /// <summary>An old answer is ignored because of its id.</summary>
    void EndProbe()
    {
        try { if (_probe is { HasExited: false }) _probe.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _probe = null;
    }

    void CheckEvidence()
    {
        using var self = Process.GetCurrentProcess();
        Log.Write($"black for {(Clock.Now - _blackSince.GetValueOrDefault(Clock.Now)).TotalSeconds:0} s, CPU time so far {self.TotalProcessorTime.TotalMilliseconds:0} ms");
        Guard("screen check", () => Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--inspect", .. ProtectedAreas().Select(MotionProbe.Area)]) { UseShellExecute = false })?.Dispose());
    }

    // --- surroundings

    void Update(Func<Conditions, Conditions> change)
    {
        var updated = change(_conditions);
        if (updated == _conditions) return;
        _conditions = updated;
        Apply(_machine.SetConditions(updated, Clock.Now));
    }

    void UpdateConditions() => Update(c => c with
    {
        Enabled = _settings.SetupDone,
        HasDisplay = ProtectedAreas().Count > 0,
        Remote = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_REMOTESESSION) != 0,
        Locked = _locked,
        Exception = _foreground is { } f ? _settings.Exceptions.Find(e => e.Equals(f, StringComparison.OrdinalIgnoreCase)) : null,
    });

    /// <summary>Mirrored displays share one area; it is protected if one of them is.</summary>
    List<Rectangle> ProtectedAreas() => [.. _displays.Where(d => _settings.IsProtected(d.Id, d.BuiltIn)).Select(d => d.Bounds).Distinct()];

    void ReadDisplays()
    {
        var before = _displays;
        Guard("reading the displays", () => _displays = Displays.Read());
        if (!before.SequenceEqual(_displays))
        {
            Log.Write($"displays: {(_displays.Count == 0 ? "none" : string.Join(", ", _displays.Select(d => $"{d.Id} {d.Bounds.Width}x{d.Bounds.Height}{(d.BuiltIn ? " built in" : "")}{(_settings.IsProtected(d.Id, d.BuiltIn) ? " protected" : "")}")))}");
            RememberDisplays();
        }
        DisplaysChanged();
    }

    void DisplaysChanged()
    {
        var areas = ProtectedAreas();
        _curtain.SetAreas(areas);
        _taskbar.SetDisplays(areas);
        UpdateConditions();
        Apply([]);
    }

    void RememberDisplays()
    {
        var added = _displays.Where(d => !_settings.Displays.Exists(s => s.Id == d.Id)).ToList();
        if (added.Count == 0) return;
        foreach (var d in added) _settings.Displays.Add(new(d.Id, d.Name, d.BuiltIn, d.BuiltIn));
        SaveSettings();
        if (_settings.SetupDone && added.Find(d => !d.BuiltIn) is { } display) Notify(Strings.NewDisplay(display.Name), OpenSettings);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnForeground(HWINEVENTHOOK hook, uint e, HWND window, int objectId, int childId, uint thread, uint time)
        => Guard("foreground", () => _instance?.ForegroundChanged(window));

    void ForegroundChanged(HWND window)
    {
        // Our own overlay must not end an exception or count as another program.
        uint process = 0;
        if (window.IsNull || PInvoke.GetWindowThreadProcessId(window, &process) == 0 || process == Environment.ProcessId) return;
        _foreground = ProgramOf(process);
        _taskbar.ForegroundChanged(window, _foreground);
        UpdateConditions();
    }

    static string? ProgramOf(uint process)
    {
        const uint max = 1024;
        var handle = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, process);
        if (handle.IsNull) return null;
        var path = stackalloc char[(int)max];
        var length = max;
        var ok = PInvoke.QueryFullProcessImageName(handle, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, &length);
        PInvoke.CloseHandle(handle);
        return ok ? Path.GetFileName(new string(path, 0, (int)length)) : null;
    }

    void RegisterHotkey()
    {
        PInvoke.UnregisterHotKey(_window.Handle, HotkeyId);
        _hotkeyTaken = _settings.BlackHotkey is { } h && !PInvoke.RegisterHotKey(_window.Handle, HotkeyId, (HOT_KEY_MODIFIERS)h.Modifiers | HOT_KEY_MODIFIERS.MOD_NOREPEAT, h.Key);
        if (_hotkeyTaken) Log.Write("the hotkey is used by another program");
    }

    nint? OnMessage(uint message, nuint wParam, nint lParam)
    {
        if (message == _taskbarCreated) { _tray.Recreate(); return 0; }
        if (message == OpenSettingsMessage) { OpenSettings(); return 0; }
        switch (message)
        {
            // Notify icon version 4: the event is in the low word.
            case TrayMessage:
                switch ((uint)(lParam & 0xFFFF))
                {
                    case PInvoke.WM_CONTEXTMENU: ShowMenu(); break;
                    case PInvoke.WM_LBUTTONDBLCLK or KeySelect: OpenSettings(); break;
                    case PInvoke.NIN_BALLOONUSERCLICK: _onBalloonClick(); break;
                }
                return 0;
            case PInvoke.WM_TIMER: OnTimer(wParam); return 0;
            case PInvoke.WM_INPUT: _guard.OnRawInput(lParam); return null;
            case PInvoke.WM_HOTKEY: BlackNow(); return 0;
            case PInvoke.WM_DISPLAYCHANGE:
                // Cover the new size at once, and look again when everything has settled.
                ReadDisplays();
                PInvoke.SetTimer(_window.Handle, DisplayTimer, (uint)DisplaySettle.TotalMilliseconds, null);
                return 0;
            case PInvoke.WM_SETTINGCHANGE:
                MenuTheme.Apply(_settings.Theme);
                ShowStatus();
                return null;
            case PInvoke.WM_WTSSESSION_CHANGE:
                _locked = (uint)wParam switch
                {
                    PInvoke.WTS_SESSION_LOCK or PInvoke.WTS_CONSOLE_DISCONNECT => true,
                    PInvoke.WTS_SESSION_UNLOCK => false,
                    _ => _locked,
                };
                Log.Write($"session change {wParam}, locked: {_locked}");
                UpdateConditions();
                return 0;
            case PInvoke.WM_POWERBROADCAST:
                OnPower((uint)wParam);
                return 1;
            // Asks the agent to exit, for example from an installer.
            case PInvoke.WM_CLOSE: Exit(); return 0;
            case PInvoke.WM_ENDSESSION when wParam != 0:
                FinishBlack();
                Log.Write("session ends");
                return 0;
        }
        return null;
    }

    void OnTimer(nuint timer)
    {
        switch (timer)
        {
            case ProtectionTimer:
                PInvoke.KillTimer(_window.Handle, ProtectionTimer);
                Apply(_machine.TimerElapsed(Clock.Read(), Clock.Now));
                break;
            case DisplayTimer:
                PInvoke.KillTimer(_window.Handle, DisplayTimer);
                ReadDisplays();
                break;
            case EvidenceTimer: CheckEvidence(); break;
            case PreviewTimer: NextPreviewStep(); break;
            case UpdateTimer:
                PInvoke.KillTimer(_window.Handle, UpdateTimer);
                OnUpdateTimer();
                break;
            case Curtain.FadeTimer: _curtain.OnFade(); break;
            case Curtain.RaiseTimer: _curtain.OnRaise(); break;
            case InputGuard.SafetyTimer: _guard.OnSafetyTimer(); break;
            case InputGuard.DrainTimer: _guard.Unhook(); break;
            case TaskbarShade.Timer: _taskbar.OnTimer(); break;
            case NumberSigns.Timer: _signs.Hide(); break;
        }
    }

    void OnPower(uint message)
    {
        switch (message)
        {
            case PInvoke.PBT_APMSUSPEND: Log.Write("standby"); break;
            case PInvoke.PBT_APMRESUMEAUTOMATIC:
                Log.Write("resumed");
                ReadDisplays();
                Apply(_machine.Resumed(Clock.Now));
                break;
            case PInvoke.PBT_APMPOWERSTATUSCHANGE when Clock.OnBattery != _onBattery:
                _onBattery = !_onBattery;
                Log.Write(_onBattery ? "on battery" : "on mains");
                Apply(_machine.SetTimes(Times, _settings.Protection.LockOnBlack, Clock.Now));
                break;
        }
    }

    // --- actions

    void BlackNow()
    {
        EndPreview();
        Apply(_machine.BlackNow(Clock.Now));
    }

    /// <summary>Dimmed, then black, then normal again. Any input ends it.</summary>
    void Preview()
    {
        if (_machine.Stage != Stage.None || _previewStep != 0) return;
        SetStage(Stage.Dim);
        _previewStep = 1;
        PInvoke.SetTimer(_window.Handle, PreviewTimer, (uint)PreviewStep.TotalMilliseconds, null);
    }

    void NextPreviewStep()
    {
        if (_previewStep++ == 1) SetStage(Stage.Black);
        else EndPreview();
    }

    void EndPreview()
    {
        if (_previewStep == 0) return;
        _previewStep = 0;
        PInvoke.KillTimer(_window.Handle, PreviewTimer);
        SetStage(Stage.None);
    }

    void ShowMenu()
    {
        var entries = new List<MenuEntry>();
        if (_settings.SetupDone)
        {
            entries.Add(new(Strings.BlackNow, BlackNow));
            entries.Add(_machine.Paused ? new(Strings.Resume, () => Apply(_machine.Unpause(Clock.Now))) : new(Strings.Pause, Children:
            [
                new(Strings.PauseHalfHour, () => Pause(TimeSpan.FromMinutes(30))),
                new(Strings.PauseHour, () => Pause(TimeSpan.FromHours(1))),
                new(Strings.PauseUntilRestart, () => Pause(null)),
            ]));
            entries.Add(new(null));
        }
        entries.Add(new(_settings.SetupDone ? Strings.Settings : Strings.ContinueSetup, OpenSettings, Default: true));
        entries.Add(new(Strings.Exit, Exit));
        PopupMenu.Show(_window.Handle, entries);
    }

    void Pause(TimeSpan? duration)
    {
        Log.Write(duration is { } d ? $"paused for {d.TotalMinutes:0} min" : "paused until restart");
        Apply(_machine.Pause(duration, Clock.Now));
    }

    static void Exit() => PInvoke.PostQuitMessage(0);

    void SaveSettings() => Guard("saving the settings", () => _store.Save(_settings));

    void ShowStatus()
    {
        var active = _machine.Obstacle is not (Obstacle.Off or Obstacle.Paused or Obstacle.Remote or Obstacle.NoDisplay);
        _tray.Update(active, $"Pixelwright\n{(_settings.SetupDone ? Strings.Status(_machine.Obstacle, _conditions.Exception) : Strings.SetupPending)}");
        SendState();
    }

    void Notify(string text, Action onClick)
    {
        _onBalloonClick = onClick;
        if (_settings.Notifications) _tray.Notify("Pixelwright", text);
    }

    static void Guard(string what, Action action)
    {
        try { action(); }
        catch (Exception e) { Log.Write($"{what} failed: {e.Message}"); }
    }

    // --- updates

    void ScheduleUpdate(TimeSpan delay)
    {
        if (_settings is { SetupDone: true, AutoUpdate: true }) PInvoke.SetTimer(_window.Handle, UpdateTimer, (uint)delay.TotalMilliseconds, null);
        else PInvoke.KillTimer(_window.Handle, UpdateTimer);
    }

    void ReadStoredUpdate()
    {
        _updateVersion = Updater.Pending();
        if (_updateVersion is { } version) _update = Updater.HasFailed(version) ? UpdatePhase.RolledBack : UpdatePhase.Ready;
    }

    void OnUpdateTimer()
    {
        if (!_settings.AutoUpdate) return;
        if (_update == UpdatePhase.Ready && !Updater.ForAllUsers) InstallAtGoodMoment();
        else CheckForUpdate();
    }

    void CheckForUpdate()
    {
        if (_update is UpdatePhase.Checking or UpdatePhase.Installing) return;
        _update = UpdatePhase.Checking;
        ScheduleUpdate(UpdateInterval);
        Process? process = null;
        Guard("update check", () => process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--update-check"]) { UseShellExecute = false }));
        if (process is null) { _update = UpdatePhase.Failed; return; }
        WhenExited(process, code => CheckFinished((Updater.Result)code));
    }

    /// <summary>Runs the action with the exit code on this thread.</summary>
    void WhenExited(Process process, Action<int> action) => new Thread(() =>
    {
        process.WaitForExit();
        var code = process.ExitCode;
        process.Dispose();
        _window.Post(() => action(code));
    }) { IsBackground = true }.Start();

    void CheckFinished(Updater.Result result)
    {
        _updateVersion = null;
        _update = result == Updater.Result.UpToDate ? UpdatePhase.UpToDate : UpdatePhase.Failed;
        if (result == Updater.Result.Ready) ReadStoredUpdate();
        Log.Write($"update check: {_update} {_updateVersion?.ToString(3)}");
        if (_update == UpdatePhase.Ready && _settings.AutoUpdate) InstallAtGoodMoment();
        ShowStatus();
    }

    /// <summary>Without asking: not while the settings are open, a video runs or the battery is low.</summary>
    void InstallAtGoodMoment()
    {
        if (Updater.ForAllUsers)
        {
            // Windows asks for an administrator, so the user has to start it.
            if (_announced != _updateVersion) Notify(Strings.UpdateReady(_updateVersion!.ToString(3)), () => Install(showSettings: false));
            _announced = _updateVersion;
            ScheduleUpdate(UpdateInterval);
            return;
        }
        ScheduleUpdate(InstallRetry);
        if (!IsOpen(motion: false)) { Log.Write("update waits for a better moment"); return; }
        // Nothing moves behind black.
        if (_machine.Stage == Stage.Black) { Install(showSettings: false); return; }
        Process? process = null;
        Guard("looking for a video", () => process = MotionProbe.Start(100, _displays.Select(d => d.Bounds).Distinct(), motion => _window.Post(() =>
        {
            // Everything may have changed meanwhile.
            if (_update == UpdatePhase.Ready && _settings.AutoUpdate && IsOpen(motion != Motion.None)) Install(showSettings: false);
            else Log.Write("update waits for a better moment");
        })));

        bool IsOpen(bool motion) => InstallGate.IsOpen(_pipe.Connected || _previewStep != 0, motion || _conditions.Exception is not null, Clock.OnBattery, Clock.BatteryPercent);
    }

    void Install(bool showSettings)
    {
        if (_update is not (UpdatePhase.Ready or UpdatePhase.RolledBack or UpdatePhase.OtherUser) || _updateVersion is null) return;
        if (Updater.ForAllUsers && RunningAgent.RunsForOtherUser)
        {
            _update = UpdatePhase.OtherUser;
            Log.Write("update: Pixelwright runs for another signed-in user");
            // From the notification there is no window that would show it.
            if (!showSettings) Notify(Strings.UpdateOtherUser, OpenSettings);
            ShowStatus();
            return;
        }
        var process = Updater.Begin(_updateVersion, _machine.Stage == Stage.Black, showSettings);
        _update = process is null ? UpdatePhase.Failed : UpdatePhase.Installing;
        ShowStatus();
        // Normally this program ends long before. Otherwise nothing was changed and it may try again.
        if (process is not null) WhenExited(process, _ =>
        {
            Log.Write("the update did not begin");
            ReadStoredUpdate();
            ScheduleUpdate(InstallRetry);
            ShowStatus();
        });
    }

    // --- settings window

    void OpenSettings()
    {
        // The click on the tray icon gives us the right to bring a window to the front; pass it on.
        PInvoke.AllowSetForegroundWindow(AnyProcess);
        if (_pipe.Connected)
        {
            _activate++;
            SendState();
            return;
        }
        _pipe.Listen();
        var path = Path.Combine(AppContext.BaseDirectory, "Settings", "Pixelwright.Settings.exe");
        if (!File.Exists(path)) { Notify(Strings.SettingsMissing, () => { }); return; }
        Guard("opening the settings window", () => Process.Start(new ProcessStartInfo(path) { UseShellExecute = false })?.Dispose());
    }

    void SendState()
    {
        if (!_pipe.Connected) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var running = _blackSince is { } since ? (Clock.Now - since).TotalSeconds : 0;
        _pipe.Send(new PipeState
        {
            Settings = _settings,
            Version = Version,
            Autostart = Autostart.IsEnabled,
            Stage = _machine.Stage,
            Obstacle = _machine.Obstacle,
            ObstacleDetail = _conditions.Exception,
            PausedUntil = _machine.PausedUntil is { } until && until != TimeSpan.MaxValue ? DateTimeOffset.Now + (until - Clock.Now) : null,
            Displays = [.. _displays.Select(d => new DisplayState(d.Id, d.Name, d.BuiltIn, _settings.IsProtected(d.Id, d.BuiltIn), true, d.Bounds.Width, d.Bounds.Height, d.Number)),
                .. _settings.Displays.Where(s => !_displays.Exists(d => d.Id == s.Id)).Select(s => new DisplayState(s.Id, s.Name, s.BuiltIn, s.Protected, false, 0, 0, 0))],
            TodaySeconds = _statistics.Today(today) + running,
            TotalSeconds = _statistics.TotalSeconds + running,
            HotkeyTaken = _hotkeyTaken,
            Update = _update,
            UpdateVersion = _updateVersion?.ToString(3),
            ForAllUsers = Updater.ForAllUsers,
            ShowSetup = _showSetup || !_settings.SetupDone,
            Activate = _activate,
        });
    }

    void OnRequest(PipeRequest r)
    {
        Log.Write($"settings window: {r.Command}");
        Guard(r.Command.ToString(), () => Execute(r));
        ShowStatus();
    }

    void Execute(PipeRequest r)
    {
        switch (r.Command)
        {
            case PipeCommand.SetOptions when r.Options is { } o:
                _settings.Protection = o.Normalize();
                SaveSettings();
                OptionsChanged();
                break;
            case PipeCommand.SetGeneral when r.General is { } g:
                var autoUpdate = _settings.AutoUpdate;
                (_settings.Language, _settings.Theme, _settings.Notifications, _settings.AutoUpdate) = (g.Language, g.Theme, g.Notifications, g.AutoUpdate);
                _settings.Normalize();
                MenuTheme.Apply(_settings.Theme);
                if (autoUpdate != _settings.AutoUpdate) ScheduleUpdate(Updater.FirstCheck);
                Strings.SetLanguage(_settings.Language);
                SaveSettings();
                break;
            case PipeCommand.SetAutostart when r.Flag is { } on: Autostart.Set(on); break;
            case PipeCommand.SetHotkey:
                _settings.BlackHotkey = r.Hotkey is { IsValid: true } h ? h : null;
                SaveSettings();
                RegisterHotkey();
                break;
            case PipeCommand.ProtectDisplay when r.Flag is { } on && _settings.Displays.FindIndex(d => d.Id == r.Id) is >= 0 and var i:
                _settings.Displays[i] = _settings.Displays[i] with { Protected = on };
                SaveSettings();
                DisplaysChanged();
                break;
            case PipeCommand.ForgetDisplay when !_displays.Exists(d => d.Id == r.Id):
                _settings.Displays.RemoveAll(d => d.Id == r.Id);
                SaveSettings();
                break;
            case PipeCommand.IdentifyDisplays: _signs.Show(_displays); break;
            case PipeCommand.SetExceptions when r.Programs is { } programs:
                _settings.Exceptions = programs;
                _settings.Normalize();
                SaveSettings();
                UpdateConditions();
                break;
            case PipeCommand.BlackNow when _settings.SetupDone: BlackNow(); break;
            case PipeCommand.Preview: Preview(); break;
            case PipeCommand.Pause: Pause(r.Minutes is { } m ? TimeSpan.FromMinutes(Math.Clamp(m, 1, 1440)) : null); break;
            case PipeCommand.Unpause: Apply(_machine.Unpause(Clock.Now)); break;
            case PipeCommand.ShowSetup: _showSetup = true; break;
            case PipeCommand.FinishSetup:
                _showSetup = false;
                if (_settings.SetupDone) break;
                _settings.SetupDone = true;
                SaveSettings();
                Log.Write("setup finished");
                ScheduleUpdate(Updater.FirstCheck);
                UpdateConditions();
                break;
            case PipeCommand.CheckUpdate when _settings.SetupDone: CheckForUpdate(); break;
            case PipeCommand.InstallUpdate: Install(showSettings: true); break;
            case PipeCommand.OpenLog: Process.Start(new ProcessStartInfo("notepad.exe", [Log.FilePath]) { UseShellExecute = false })?.Dispose(); break;
        }
    }

    void OptionsChanged()
    {
        _taskbar.Set(false);
        _taskbar.Configure(_settings.Protection, _start.TestTimings);
        Apply(_machine.SetTimes(Times, _settings.Protection.LockOnBlack, Clock.Now));
    }
}
