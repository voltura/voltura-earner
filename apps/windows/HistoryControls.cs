using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Markup;
using VolturaEarner.Ui;
using VolturaEarner.Features.Reports;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Platform;

namespace VolturaEarner;

public partial class MainWindow
{
    private ReportRange? _customRange;
    private ReportPeriod _stride;
    private bool _changingRange;
    private string? _selectedHistoryTask;
    internal string[] HistoryTasks { get; set; } = [];
    internal ReportRange CurrentReport(DateOnly day) => (Period == ReportPeriod.Custom && _customRange != null
        ? _customRange
        : ReportRange.For(day, Period, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek)) with
    { Task = _selectedHistoryTask };
    private void HistorySelection(object sender, SelectionChangedEventArgs args)
    {
        if (EditHistory != null && DeleteHistory != null)
        {
            EditHistory.IsEnabled = DeleteHistory.IsEnabled = WorkGrid.SelectedItem != null;
            EditHistory.Opacity = DeleteHistory.Opacity = EditHistory.IsEnabled
                ? 1
                : 0.45;
        }
    }

    private void PeriodChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingRange || PeriodChoice == null)
        {
            return;
        }

        if (Period == ReportPeriod.Custom)
        {
            var previous = e.RemovedItems.Count == 0
                ? 0
                : PeriodChoice.Items.IndexOf(e.RemovedItems[0]);

            _changingRange = true;
            PeriodChoice.SelectedIndex = previous;
            _changingRange = false;
            FilterReport(sender, e);

            return;
        }

        _stride = Period;
        ActionRequested?.Invoke("refresh-history");
    }
    private void MoreHistory(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender };
        var erase = new MenuItem { Header = Strings.Current["EraseAllHistoryMore"] };

        erase.Click += (_, _) => ActionRequested?.Invoke("erase");
        menu.Items.Add(erase);
        menu.IsOpen = true;
    }
    private void PreviousReport(object sender, RoutedEventArgs e) => MovePeriod(-1);
    private void NextReport(object sender, RoutedEventArgs e) => MovePeriod(1);
    private void MovePeriod(int delta)
    {
        if (Period == ReportPeriod.All)
        {
            return;
        }

        SetRange(CurrentReport(DateOnly.FromDateTime(DateTime.Today)).Shift(delta, _stride));
    }
    private void SetRange(ReportRange range)
    {
        _changingRange = true;
        _customRange = range;
        PeriodChoice.SelectedIndex = (int)ReportPeriod.Custom;
        _changingRange = false;
        ActionRequested?.Invoke("refresh-history");
    }
    private void FilterReport(object sender, RoutedEventArgs e)
    {
        var range = CurrentReport(DateOnly.FromDateTime(DateTime.Today));
        var s = Strings.Current;
        var panel = new StackPanel { Margin = new Thickness(18) };
        var dialog = new Window { Owner = this, Title = s["ReportFilters"], Width = 380, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground, Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };

        WindowWorkAreaPlacement.ConstrainAndCenterOnFirstLoad(dialog);

        void Field(string key, Control input)
        {
            panel.Children.Add(new TextBlock { Text = s[key], Margin = new Thickness(0, 8, 0, 4) });
            AutomationProperties.SetName(input, s[key]);
            panel.Children.Add(input);
        }

        var tasks = new ComboBox { ItemsSource = new[] { s["AllTasks"] }.Concat(HistoryTasks).ToArray(), SelectedIndex = Array.IndexOf(HistoryTasks, _selectedHistoryTask) + 1 };
        var language = XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);
        var from = new DatePicker { Language = language, SelectedDate = range.From.ToDateTime(TimeOnly.MinValue) };
        var through = new DatePicker { Language = language, SelectedDate = range.Through.ToDateTime(TimeOnly.MinValue) };

        Field("Task", tasks);
        Field("FromDate", from);
        Field("UntilDate", through);

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap };

        panel.Children.Add(error);

        var buttons = new WrapPanel { Margin = new Thickness(0, 16, 0, 0) };
        var apply = new Button { Content = s["Refresh"], MinWidth = 120, IsDefault = true };

        buttons.Children.Add(apply);
        buttons.Children.Add(new Button { Content = s["Cancel"], MinWidth = 120, IsCancel = true });
        panel.Children.Add(buttons);
        apply.Click += (_, _) =>
        {
            if (from.SelectedDate is not DateTime start || through.SelectedDate is not DateTime end || end < start)
            {
                error.Text = s["RangeError"];

                return;
            }

            _selectedHistoryTask = tasks.SelectedIndex <= 0
                ? null
                : (string)tasks.SelectedItem;
            dialog.DialogResult = true;

            var dates = new ReportRange(DateOnly.FromDateTime(start), DateOnly.FromDateTime(end));

            if (dates.From == range.From && dates.Through == range.Through)
            {
                ActionRequested?.Invoke("refresh-history");
            }
            else
            {
                _stride = ReportPeriod.Custom;
                SetRange(dates);
            }
        };

        dialog.ShowDialog();
    }
}

internal sealed partial class AppRuntime
{
    private (WorkEntry Entry, WorkDay Day)? _undo;
    private System.Windows.Threading.DispatcherTimer? _undoTimer;
    private void ClearUndo()
    {
        _undoTimer?.Stop();
        _undo = null;
        Window.UndoHistory.Visibility = Visibility.Collapsed;
    }
    private void RememberDeleted(WorkEntry entry, WorkDay day)
    {
        ClearUndo();
        _undo = (entry, day);
        Window.UndoHistory.Visibility = Visibility.Visible;

        if (_undoTimer == null)
        {
            _undoTimer = new() { Interval = TimeSpan.FromSeconds(30) };

            _undoTimer.Tick += (_, _) => ClearUndo();
        }

        _undoTimer.Start();
    }
    private async Task UndoDeleteAsync()
    {
        if (_undo is not { } deleted)
        {
            return;
        }

        Session.Pause();
        await SaveWorkAsync();

        var data = (await Task.Run(Session.Snapshot)).Data;
        var days = data.Days.Any(d => d.Date == deleted.Day.Date)
            ? data.Days
            : [.. data.Days, deleted.Day];

        await CommitDraftAsync(new(1, [.. data.Entries, deleted.Entry], days));
        ClearUndo();
        await RefreshHistoryAsync();
    }
}
