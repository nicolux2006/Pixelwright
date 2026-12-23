using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;

namespace Pixelwright.Settings.Pages;

public sealed partial class InfoPage : UserControl, IStateView
{
    public InfoPage() => InitializeComponent();

    public void Apply(PipeState s)
    {
        Version.Text = S.Version(s.Version);
        UpdateCard.Description = S.UpdateState(s);
        Install.Visibility = Ui.Show(s.Update is UpdatePhase.Ready or UpdatePhase.RolledBack or UpdatePhase.OtherUser);
        Install.Content = s.Update is UpdatePhase.RolledBack or UpdatePhase.OtherUser ? S.TryAgain : S.InstallNow;
    }

    void OnCheck(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.CheckUpdate);
    void OnInstall(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.InstallUpdate);
    void OnSetup(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.ShowSetup);
    void OnLog(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.OpenLog);
}
