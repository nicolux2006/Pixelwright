using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Pixelwright.Core.Ipc;
using Pixelwright.Core.Protection;
using Pixelwright.Core.Settings;
using Windows.System;
using Windows.UI.Core;

namespace Pixelwright.Settings.Pages;

public sealed partial class ProtectionPage : UserControl, IStateView
{
    /// <summary>A slider is saved when it rests, not at every step.</summary>
    readonly DispatcherTimer _slide = new() { Interval = TimeSpan.FromMilliseconds(300) };
    ProtectionOptions? _options;
    Hotkey? _hotkey;
    bool _applying, _recording;

    public ProtectionPage()
    {
        InitializeComponent();
        _applying = true;
        foreach (var box in new[] { BlackSeconds, DimSeconds, BatteryBlackSeconds, BatteryDimSeconds }) TimeBox.Fill(box, TimeBox.Idle);
        TimeBox.Fill(TaskbarSeconds, TimeBox.Taskbar);
        TimeBox.Fill(MaxHold, TimeBox.Hold);
        _slide.Tick += (_, _) => Save();
        Unloaded += (_, _) => { if (_slide.IsEnabled) Save(); };
    }

    public void Apply(PipeState s)
    {
        _hotkey = s.Settings.BlackHotkey;
        HotkeyBar.IsOpen = s.HotkeyTaken;
        if (!_recording) ShowHotkey();
        PreviewButton.IsEnabled = s.Displays.Exists(d => d is { Protected: true, Connected: true });
        PreviewCard.Description = PreviewButton.IsEnabled ? S.PreviewHint : S.PreviewNoDisplay;
        // The slider being moved is newer than this state.
        if (_slide.IsEnabled) return;

        _applying = true;
        var o = _options = s.Settings.Protection;
        BlackEnabled.IsOn = o.BlackEnabled;
        TimeBox.Set(BlackSeconds, o.BlackSeconds);
        DimEnabled.IsOn = o.DimEnabled;
        TimeBox.Set(DimSeconds, o.DimSeconds);
        DimBrightness.Value = o.DimBrightness;
        BatteryTimes.IsOn = o.BatteryTimes;
        TimeBox.Set(BatteryBlackSeconds, o.BatteryBlackSeconds);
        TimeBox.Set(BatteryDimSeconds, o.BatteryDimSeconds);
        TaskbarEnabled.IsOn = o.TaskbarEnabled;
        TimeBox.Set(TaskbarSeconds, o.TaskbarSeconds);
        TaskbarDimming.Value = o.TaskbarDimming;
        LockOnBlack.IsOn = o.LockOnBlack;
        TimeBox.Set(MaxHold, o.MaxHoldMinutes * 60);

        BlackCard.IsEnabled = BatteryBlackCard.IsEnabled = LockOnBlack.IsEnabled = o.BlackEnabled;
        DimCard.IsEnabled = DimBrightnessCard.IsEnabled = BatteryDimCard.IsEnabled = o.DimEnabled;
        BatteryBlackCard.Visibility = BatteryDimCard.Visibility = Ui.Show(o.BatteryTimes);
        TaskbarCard.IsEnabled = TaskbarDimmingCard.IsEnabled = o.TaskbarEnabled;
        OrderBar.IsOpen = o is { DimEnabled: true, BlackEnabled: true } && (o.BlackSeconds <= o.DimSeconds || (o.BatteryTimes && o.BatteryBlackSeconds <= o.BatteryDimSeconds));
        ShowPercent();
        _applying = false;
    }

    void ShowPercent()
    {
        DimBrightnessText.Text = $"{DimBrightness.Value:0} %";
        TaskbarDimmingText.Text = $"{TaskbarDimming.Value:0} %";
    }

    void OnChanged(object sender, RoutedEventArgs e) => Save();
    void OnTime(object sender, SelectionChangedEventArgs e) => Save();

    void OnSlide(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_applying || _options is null) return;
        ShowPercent();
        _slide.Stop();
        _slide.Start();
    }

    void Save()
    {
        if (_applying || _options is null) return;
        _slide.Stop();
        var o = _options with
        {
            BlackEnabled = BlackEnabled.IsOn,
            BlackSeconds = TimeBox.Get(BlackSeconds),
            DimEnabled = DimEnabled.IsOn,
            DimSeconds = TimeBox.Get(DimSeconds),
            DimBrightness = (int)DimBrightness.Value,
            BatteryTimes = BatteryTimes.IsOn,
            BatteryBlackSeconds = TimeBox.Get(BatteryBlackSeconds),
            BatteryDimSeconds = TimeBox.Get(BatteryDimSeconds),
            TaskbarEnabled = TaskbarEnabled.IsOn,
            TaskbarSeconds = TimeBox.Get(TaskbarSeconds),
            TaskbarDimming = (int)TaskbarDimming.Value,
            LockOnBlack = LockOnBlack.IsOn,
            MaxHoldMinutes = TimeBox.Get(MaxHold) / 60,
        };
        if (o != _options) AgentLink.Send(new PipeRequest { Command = PipeCommand.SetOptions, Options = _options = o });
    }

    void OnReset(object sender, RoutedEventArgs e)
    {
        ResetFlyout.Hide();
        _slide.Stop();
        AgentLink.Send(new PipeRequest { Command = PipeCommand.SetOptions, Options = new() });
    }

    void OnPreview(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.Preview);

    // --- hotkey

    void ShowHotkey()
    {
        _recording = false;
        HotkeyButton.Content = _hotkey is { } h ? NameOf(h) : S.HotkeyNone;
        HotkeyRemove.Visibility = Ui.Show(_hotkey is not null);
    }

    void OnHotkey(object sender, RoutedEventArgs e)
    {
        _recording = true;
        HotkeyButton.Content = S.HotkeyPress;
    }

    void OnHotkeyLostFocus(object sender, RoutedEventArgs e) => ShowHotkey();
    void OnHotkeyRemove(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.SetHotkey);

    void OnHotkeyKey(object sender, KeyRoutedEventArgs e)
    {
        if (!_recording) return;
        var hotkey = new Hotkey((Down(VirtualKey.Menu) ? Hotkey.Alt : 0) | (Down(VirtualKey.Control) ? Hotkey.Control : 0) | (Down(VirtualKey.Shift) ? Hotkey.Shift : 0)
            | (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows) ? Hotkey.Windows : 0), (uint)e.Key);
        // Without a modifier Tab still moves on, so the keyboard is never trapped here.
        if (e.Key == VirtualKey.Tab && hotkey.Modifiers is 0 or Hotkey.Shift) return;
        e.Handled = true;
        if (e.Key == VirtualKey.Escape && hotkey.Modifiers == 0) { ShowHotkey(); return; }
        if (e.Key is VirtualKey.Shift or VirtualKey.Control or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows
            or >= VirtualKey.LeftShift and <= VirtualKey.RightMenu) return;
        if (!hotkey.IsValid) { HotkeyButton.Content = S.HotkeyInvalid; return; }
        _hotkey = hotkey;
        ShowHotkey();
        AgentLink.Send(new PipeRequest { Command = PipeCommand.SetHotkey, Hotkey = hotkey });
    }

    static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    static unsafe string NameOf(Hotkey h)
    {
        const uint scanCode = 4;
        const int max = 64;
        var code = MapVirtualKeyW(h.Key, scanCode);
        var text = stackalloc char[max];
        // Bit 24 tells arrows and the like from the number pad.
        var length = GetKeyNameTextW((int)((code & 0xFF) << 16 | ((code & 0xFF00) != 0 ? 1u << 24 : 0)), text, max);
        var key = length > 0 ? new string(text, 0, length) : ((VirtualKey)h.Key).ToString();
        return string.Join(" + ", new[]
        {
            (h.Modifiers & Hotkey.Windows) != 0 ? "Win" : null, (h.Modifiers & Hotkey.Control) != 0 ? S.KeyControl : null,
            (h.Modifiers & Hotkey.Alt) != 0 ? "Alt" : null, (h.Modifiers & Hotkey.Shift) != 0 ? S.KeyShift : null, key,
        }.OfType<string>());
    }

    [LibraryImport("user32.dll")]
    private static partial uint MapVirtualKeyW(uint code, uint type);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetKeyNameTextW(int code, char* text, int size);
}
