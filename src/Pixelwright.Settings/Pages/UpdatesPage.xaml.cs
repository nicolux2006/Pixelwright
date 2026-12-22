using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;

namespace Pixelwright.Settings.Pages;

public sealed partial class UpdatesPage : UserControl, IStateView
{
    GeneralSettings? _general;
    bool _applying;

    public UpdatesPage() => InitializeComponent();

    public void Apply(PipeState s)
    {
        _applying = true;
        _general = new(s.Settings.Language, s.Settings.Notifications, s.Settings.AutoUpdate);
        AutoUpdate.IsOn = _general.AutoUpdate;
        _applying = false;
    }

    void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_applying || _general is null || _general.AutoUpdate == AutoUpdate.IsOn) return;
        AgentLink.Send(new PipeRequest { Command = PipeCommand.SetGeneral, General = _general = _general with { AutoUpdate = AutoUpdate.IsOn } });
    }
}
