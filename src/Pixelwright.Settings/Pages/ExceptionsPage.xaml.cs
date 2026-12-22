using System.Diagnostics;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Pixelwright.Core.Ipc;
using Pixelwright.Core.Settings;

namespace Pixelwright.Settings.Pages;

public sealed partial class ExceptionsPage : UserControl, IStateView
{
    List<string> _programs = [], _running = [];

    public ExceptionsPage() => InitializeComponent();

    public void Apply(PipeState s)
    {
        Empty.Visibility = Ui.Show(s.Settings.Exceptions.Count == 0);
        if (s.Settings.Exceptions.SequenceEqual(_programs)) return;
        _programs = s.Settings.Exceptions;
        List.Children.Clear();
        foreach (var program in _programs)
        {
            var remove = new Button { Content = S.Remove };
            AutomationProperties.SetName(remove, $"{S.Remove}: {program}");
            remove.Click += (_, _) => Send(_programs.Where(p => p != program));
            List.Children.Add(new SettingsCard { Header = program, Content = remove });
        }
    }

    static void Send(IEnumerable<string> programs) => AgentLink.Send(new PipeRequest { Command = PipeCommand.SetExceptions, Programs = [.. programs] });

    /// <summary>Programs with a window. Only the name is needed, so elevated ones appear as well.</summary>
    static List<string> ReadRunning()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process)
                try { if (process.MainWindowHandle != 0 && process.Id != Environment.ProcessId) names.Add(process.ProcessName + ".exe"); }
                catch (InvalidOperationException) { }
        return [.. names];
    }

    void Suggest()
    {
        Program.ItemsSource = _running.Where(r => r.Contains(Program.Text.Trim(), StringComparison.OrdinalIgnoreCase) && !_programs.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
        Program.IsSuggestionListOpen = true;
    }

    async void OnProgramFocus(object sender, RoutedEventArgs e)
    {
        _running = await Task.Run(ReadRunning);
        if (Program.FocusState != FocusState.Unfocused || Program.Text == "") Suggest();
    }

    void OnProgramText(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
    {
        InvalidBar.IsOpen = false;
        if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) Suggest();
    }

    void OnProgramSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e) => Add(e.ChosenSuggestion as string ?? e.QueryText);
    void OnAdd(object sender, RoutedEventArgs e) => Add(Program.Text);

    void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var name = AppSettings.ProgramName(text);
        InvalidBar.IsOpen = name is null;
        if (name is null) return;
        Program.Text = "";
        Send([.. _programs, name]);
    }

    async void OnBrowse(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker(MainWindow.Id);
        picker.FileTypeFilter.Add(".exe");
        if (await picker.PickSingleFileAsync() is { } file) Add(file.Path);
    }
}
