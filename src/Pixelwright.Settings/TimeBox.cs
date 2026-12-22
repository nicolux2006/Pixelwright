using Microsoft.UI.Xaml.Controls;

namespace Pixelwright.Settings;

/// <summary>Fills a ComboBox with times. Tags are seconds, 0 for never.</summary>
static class TimeBox
{
    public static readonly int[] Idle = [30, 60, 120, 180, 300, 600, 900, 1200, 1800, 2700, 3600, 7200];
    public static readonly int[] Taskbar = [3, 5, 10, 20, 30, 60, 120, 300];
    public static readonly int[] Hold = [300, 600, 900, 1800, 2700, 3600, 7200, 14400];

    public static void Fill(ComboBox box, int[] times, bool never = false)
    {
        foreach (var t in times) box.Items.Add(Item(t));
        if (never) box.Items.Add(Item(0));
    }

    static ComboBoxItem Item(int seconds) => new() { Content = seconds == 0 ? S.Never : S.Duration(seconds), Tag = seconds };

    public static int Get(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as int? ?? 0;

    public static void Set(ComboBox box, int seconds)
    {
        var item = box.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag as int? == seconds);
        // A time written into the settings file by hand.
        if (item is null) box.Items.Add(item = Item(seconds));
        box.SelectedItem = item;
    }
}
