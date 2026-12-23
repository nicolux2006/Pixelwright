using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;
using Pixelwright.Core.Protection;

namespace Pixelwright.Settings;

/// <summary>First setup in five steps. Displays are chosen at once, so the preview shows them; everything else is sent at the end.</summary>
public sealed partial class SetupView : UserControl, IStateView
{
    readonly bool _firstTime;
    readonly ProtectionOptions _options;
    PipeState _state;
    int _step;

    public SetupView(PipeState state)
    {
        InitializeComponent();
        _state = state;
        _firstTime = !state.Settings.SetupDone;
        var o = _options = state.Settings.Protection;
        TimeBox.Fill(DimAfter, TimeBox.Idle, never: true);
        TimeBox.Fill(BlackAfter, TimeBox.Idle, never: true);
        TimeBox.Set(DimAfter, o.DimEnabled ? o.DimSeconds : 0);
        TimeBox.Set(BlackAfter, o.BlackEnabled ? o.BlackSeconds : 0);
        TaskbarEnabled.IsOn = o.TaskbarEnabled;
        Autostart.IsOn = _firstTime || state.Autostart;
        AutoUpdate.IsOn = state.Settings.AutoUpdate;
        Show(0);
        // Otherwise it would be "Skip", and Enter would end the setup.
        Loaded += (_, _) => NextButton.Focus(FocusState.Programmatic);
    }

    public void Apply(PipeState state)
    {
        _state = state;
        Displays.Apply(state);
        BuiltInBar.IsOpen = !state.Displays.Exists(d => d is { BuiltIn: true, Connected: true });
        PreviewButton.IsEnabled = state.Displays.Exists(d => d is { Protected: true, Connected: true });
        PreviewCard.Description = PreviewButton.IsEnabled ? S.PreviewHint : S.PreviewNoDisplay;
        if (_step == Steps.Children.Count - 1) ShowSummary();
    }

    void Show(int step)
    {
        _step = step;
        for (var i = 0; i < Steps.Children.Count; i++) Steps.Children[i].Visibility = Ui.Show(i == step);
        var last = step == Steps.Children.Count - 1;
        StepText.Text = S.StepOf(step + 1, Steps.Children.Count);
        NextButton.Content = last ? S.Finish : S.Next;
        BackButton.IsEnabled = step > 0;
        SkipButton.Visibility = Ui.Show(!last);
        if (last) ShowSummary();
        Scroller.ChangeView(null, 0, null, true);
    }

    static string TimeText(ComboBox box) => TimeBox.Get(box) is > 0 and var s ? S.Duration(s) : S.Never;

    void ShowSummary()
    {
        string[] lines =
        [
            S.SummaryDisplays(string.Join(", ", _state.Displays.Where(d => d is { Protected: true, Connected: true }).Select(DisplayList.NameOf))),
            $"{S.DimAfter}: {TimeText(DimAfter)}",
            $"{S.BlackAfter}: {TimeText(BlackAfter)}",
            S.SummaryLine(S.TaskbarEnabled, TaskbarEnabled.IsOn),
            S.SummaryLine(S.Autostart, Autostart.IsOn),
            S.SummaryLine(S.AutoUpdate, AutoUpdate.IsOn),
        ];
        Summary.Children.Clear();
        foreach (var line in lines) Summary.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
    }

    void OnNext(object sender, RoutedEventArgs e)
    {
        if (_step < Steps.Children.Count - 1) { Show(_step + 1); return; }
        int dim = TimeBox.Get(DimAfter), black = TimeBox.Get(BlackAfter);
        AgentLink.Send(new PipeRequest
        {
            Command = PipeCommand.SetOptions,
            Options = _options with
            {
                DimEnabled = dim > 0,
                DimSeconds = dim > 0 ? dim : _options.DimSeconds,
                BlackEnabled = black > 0,
                BlackSeconds = black > 0 ? black : _options.BlackSeconds,
                TaskbarEnabled = TaskbarEnabled.IsOn,
            },
        });
        AgentLink.Send(new PipeRequest { Command = PipeCommand.SetGeneral, General = new(_state.Settings.Language, _state.Settings.Theme, _state.Settings.Notifications, AutoUpdate.IsOn) });
        if (Autostart.IsOn != _state.Autostart) AgentLink.Send(new PipeRequest { Command = PipeCommand.SetAutostart, Flag = Autostart.IsOn });
        AgentLink.Send(PipeCommand.FinishSetup);
    }

    void OnBack(object sender, RoutedEventArgs e) => Show(_step - 1);

    /// <summary>First time: take the defaults. Later: leave everything as it is.</summary>
    void OnSkip(object sender, RoutedEventArgs e)
    {
        if (_firstTime) AgentLink.Send(new PipeRequest { Command = PipeCommand.SetAutostart, Flag = true });
        AgentLink.Send(PipeCommand.FinishSetup);
    }

    void OnIdentify(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.IdentifyDisplays);
    void OnPreview(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.Preview);
}
