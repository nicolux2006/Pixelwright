using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;

namespace Pixelwright.Settings.Pages;

public sealed partial class GeneralPage : UserControl, IStateView
{
    GeneralSettings? _general;
    bool _autostart, _applying;

    public GeneralPage() => InitializeComponent();

    public void Apply(PipeState s)
    {
        _applying = true;
        _general = new(s.Settings.Language, s.Settings.Theme, s.Settings.Notifications, s.Settings.AutoUpdate);
        Autostart.IsOn = _autostart = s.Autostart;
        Notifications.IsOn = _general.Notifications;
        AutoUpdate.IsOn = _general.AutoUpdate;
        AutoUpdateCard.Description = s.ForAllUsers ? S.AutoUpdateForAll : S.AutoUpdateHint;
        ThemeBox.SelectedIndex = _general.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        LanguageBox.SelectedIndex = _general.Language switch { "de" => 1, "en" => 2, _ => 0 };
        _applying = false;
    }

    void OnAutostart(object sender, RoutedEventArgs e)
    {
        if (!_applying && Autostart.IsOn != _autostart) AgentLink.Send(new PipeRequest { Command = PipeCommand.SetAutostart, Flag = Autostart.IsOn });
    }

    void OnChanged(object sender, RoutedEventArgs e) => Save();
    void OnChoice(object sender, SelectionChangedEventArgs e) => Save();

    static string? Choice(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    void Save()
    {
        if (_applying || _general is null) return;
        var g = new GeneralSettings(Choice(LanguageBox), Choice(ThemeBox), Notifications.IsOn, AutoUpdate.IsOn);
        if (g != _general) AgentLink.Send(new PipeRequest { Command = PipeCommand.SetGeneral, General = _general = g });
    }
}
