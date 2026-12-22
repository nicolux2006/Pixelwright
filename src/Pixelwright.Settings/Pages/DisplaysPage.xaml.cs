using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;

namespace Pixelwright.Settings.Pages;

public sealed partial class DisplaysPage : UserControl, IStateView
{
    public DisplaysPage() => InitializeComponent();
    public void Apply(PipeState s) => List.Apply(s);
    void OnIdentify(object sender, RoutedEventArgs e) => AgentLink.Send(PipeCommand.IdentifyDisplays);
}
