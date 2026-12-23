using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;
using Pixelwright.Core.Protection;

namespace Pixelwright.Settings.Pages;

public sealed partial class OverviewPage : UserControl, IStateView
{
    const string PauseGlyph = "\uE769", Waiting = "\uE916", OffGlyph = "\uE7BA";

    public OverviewPage() => InitializeComponent();

    public void Apply(PipeState s)
    {
        var paused = s.Obstacle == Obstacle.Paused;
        // Only announce real changes to screen readers.
        if (Status.Text != S.Status(s)) Status.Text = S.Status(s);
        Reason.Text = S.Reason(s);
        ActiveSymbol.Visibility = Ui.Show(s.Obstacle == Obstacle.None);
        RestingSymbol.Visibility = Ui.Show(s.Obstacle != Obstacle.None);
        RestingSymbol.Glyph = s.Obstacle switch { Obstacle.Off or Obstacle.NoDisplay => OffGlyph, Obstacle.Paused => PauseGlyph, _ => Waiting };
        BlackButton.IsEnabled = s.Displays.Exists(d => d is { Protected: true, Connected: true });
        PauseButton.Visibility = Ui.Show(!paused);
        ResumeButton.Visibility = Ui.Show(paused);
        TodayTime.Text = S.Span(s.TodaySeconds);
        TotalTime.Text = S.Span(s.TotalSeconds);
    }

    void OnBlack(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.BlackNow);
    void OnPauseHalf(object sender, RoutedEventArgs e) => AgentLink.Send(new PipeRequest { Command = PipeCommand.Pause, Minutes = 30 });
    void OnPauseHour(object sender, RoutedEventArgs e) => AgentLink.Send(new PipeRequest { Command = PipeCommand.Pause, Minutes = 60 });
    void OnPauseLong(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.Pause);
    void OnResume(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.Unpause);
}
