using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using VolturaEarner.Features.Settings;
using ComboBox = System.Windows.Controls.ComboBox;

namespace VolturaEarner.Ui;

public sealed class WorkToolsOptions : StackPanel
{
    private static readonly int[] Minutes = [0, 1, 5, 10, 15, 20, 30, 45, 60];
    private readonly ComboBox _idle = new();
    private readonly ComboBox _shortcut = new();

    public WorkToolsOptions()
    {
        AddChoice(_idle);
        AddChoice(_shortcut);
    }

    private void AddChoice(ComboBox choice)
    {
        Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 4) });
        Children.Add(choice);
    }

    internal void Populate(AppSettings settings)
    {
        var strings = Strings.Current;
        var off = strings["ToolsDisabled"];

        ((TextBlock)Children[0]).Text = strings["IdleReview"];
        ((TextBlock)Children[2]).Text = strings["TimerShortcut"];
        AutomationProperties.SetName(_idle, strings["IdleReview"]);
        AutomationProperties.SetName(_shortcut, strings["TimerShortcut"]);
        _idle.ItemsSource = Minutes.Select(m => m == 0
            ? off
            : m.ToString(strings.Culture)).ToArray();
        _idle.SelectedIndex = Math.Max(0, Array.IndexOf(Minutes, settings.IdleReviewMinutes));
        _shortcut.ItemsSource = Enumerable.Range(0, 27).Select(n => n == 0
            ? off
            : $"Ctrl + Alt + Shift + {(char)(64 + n)}").ToArray();
        _shortcut.SelectedIndex = IsShortcut(settings.TimerShortcut)
            ? settings.TimerShortcut[0] - 64
            : 0;
    }

    internal static bool IsShortcut(string? value) => value is { Length: 1 } && value[0] is >= 'A' and <= 'Z';

    internal AppSettings Read(AppSettings settings) => settings with
    {
        IdleReviewMinutes = Minutes[Math.Max(0, _idle.SelectedIndex)],
        TimerShortcut = _shortcut.SelectedIndex > 0
            ? ((char)(64 + _shortcut.SelectedIndex)).ToString()
            : "",
    };
}
