using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pixelwright.Core.Ipc;

namespace Pixelwright.Settings;

/// <summary>One card with a switch for every display. Cards are kept while the displays stay the same, so the focus is not lost.</summary>
public sealed partial class DisplayList : StackPanel
{
    readonly Dictionary<string, (SettingsCard Card, ToggleSwitch Switch)> _cards = [];
    string _shown = "";
    bool _applying;

    /// <summary>Also show displays that are not connected.</summary>
    public bool ShowAll { get; set; }

    public DisplayList() => Spacing = 4;

    public static string NameOf(DisplayState d) => d.Name is { Length: > 0 } name ? name : d.BuiltIn ? S.BuiltInName : S.UnnamedDisplay;

    public void Apply(PipeState state)
    {
        _applying = true;
        var displays = state.Displays.Where(d => ShowAll || d.Connected).ToList();
        var shown = string.Join('|', displays.Select(d => $"{d.Id} {d.Connected}"));
        if (shown != _shown)
        {
            _shown = shown;
            Children.Clear();
            _cards.Clear();
            foreach (var d in displays) Children.Add(Create(d));
        }
        foreach (var d in displays)
        {
            var (card, toggle) = _cards[d.Id];
            card.Description = S.DisplayLine(d);
            toggle.IsOn = d.Protected;
        }
        _applying = false;
    }

    SettingsCard Create(DisplayState d)
    {
        var name = NameOf(d);
        var toggle = new ToggleSwitch { OnContent = S.OnLabel, OffContent = S.OffLabel };
        AutomationProperties.SetName(toggle, name);
        toggle.Toggled += (_, _) => { if (!_applying) AgentLink.Send(new PipeRequest { Command = PipeCommand.ProtectDisplay, Id = d.Id, Flag = toggle.IsOn }); };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (!d.Connected)
        {
            var forget = new Button { Content = S.Forget };
            AutomationProperties.SetName(forget, $"{S.Forget}: {name}");
            forget.Click += (_, _) => AgentLink.Send(new PipeRequest { Command = PipeCommand.ForgetDisplay, Id = d.Id });
            content.Children.Add(forget);
        }
        content.Children.Add(toggle);
        var card = new SettingsCard { Header = name, HeaderIcon = new FontIcon { Glyph = d.BuiltIn ? "\uE7F8" : "\uE7F4" }, Content = content };
        _cards[d.Id] = (card, toggle);
        return card;
    }
}
