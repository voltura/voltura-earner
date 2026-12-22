using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using VolturaEarner.Features.Settings;

namespace VolturaEarner;

public partial class MainWindow
{
    private AppSettings? _committed;
    private bool _checkingEdits;

    private void WatchPreferences()
    {
        PreferenceFields.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(Edited));
        PreferenceFields.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(Edited));
        PreferenceFields.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(Edited));
        PreferenceFields.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(Edited));

        void Edited(object sender, RoutedEventArgs args)
        {
            if (_populating || _checkingEdits || _committed is null)
            {
                return;
            }

            _checkingEdits = true;
            _ = Dispatcher.InvokeAsync(() =>
            {
                _checkingEdits = false;

                var changed = true;

                try
                {
                    changed = ApplyTodayCheck.IsChecked == true || ReadSettings(_committed) != (_committed with { FirstRun = false });
                }
                catch (InvalidDataException) { }

                DirtyNote.Visibility = changed
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            });
        }
    }

    internal bool PendingTrackingChanges(AppSettings current)
    {
        if (current.FirstRun || ApplyTodayCheck.IsChecked == true)
        {
            return true;
        }

        try
        {
            return ChangesTracking(current, ReadSettings(current));
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }

    internal static bool ChangesTracking(AppSettings old, AppSettings next) =>
        old.HourlyRate != next.HourlyRate || old.Currency != next.Currency ||
        old.DailyHours != next.DailyHours || old.DailyCost != next.DailyCost ||
        old.Overtime != next.Overtime || old.CustomOvertimeRate != next.CustomOvertimeRate ||
        old.WorkDirectory != next.WorkDirectory || old.SaveWorkLog != next.SaveWorkLog;
}
