using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;

namespace Pixelwright.Settings.Pages;

public sealed partial class InfoPage : UserControl, IStateView
{
    public InfoPage() => InitializeComponent();
    public void Apply(PipeState s) => Version.Text = S.Version(s.Version);
    void OnSetup(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.ShowSetup);
    void OnLog(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.OpenLog);
}
