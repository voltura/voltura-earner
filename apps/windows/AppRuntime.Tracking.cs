using System.Windows;
using VolturaEarner.Ui;

namespace VolturaEarner;

internal sealed partial class AppRuntime
{
    private enum TrackingCommand { Toggle, Regular, Overtime }
    private readonly WorkFeedback _feedback;

    private void RequestSetup()
    {
        LiveWindow.Hide();
        Open();
        Window.Pages.SelectedIndex = 2;
        Window.PreferenceScroll.ScrollToTop();
        Window.RateInput.Focus();
        Window.RateInput.SelectAll();
        Window.StatusText.Text = Strings.Current["SaveBeforeTracking"];
    }

    private async Task TrackAsync(TrackingCommand command)
    {
        if (command == TrackingCommand.Toggle && Session.Running)
        {
            Session.Pause();
            await SaveWorkAsync();
            _feedback.TrackingChanged(false, Session.Settings.SaveWorkLog);

            return;
        }

        if (Window.PendingTrackingChanges(Session.Settings))
        {
            RequestSetup();

            return;
        }

        Session.Pause();
        await SaveWorkAsync();
        Session.Start(Session.Settings.SelectedTask, command == TrackingCommand.Overtime);
        _feedback.TrackingChanged(true, Session.Settings.SaveWorkLog);
    }

    private async Task ApplyPreferencesAsync(bool start)
    {
        var settings = Window.ReadSettings(Session.Settings);
        var applyToday = Window.ApplyTodayCheck.IsChecked == true;
        var setup = Session.Settings.FirstRun;

        if (applyToday || MainWindow.ChangesTracking(Session.Settings, settings))
        {
            Session.Pause();
            await SaveWorkAsync();
        }

        await SaveSettingsAsync(settings);

        if (applyToday)
        {
            var snapshot = await Task.Run(Session.Snapshot);
            var today = Session.Today;
            var data = snapshot.Data with
            {
                Days = snapshot.Data.Days.Select(d => d.Date == today
                    ? d with { TargetHours = settings.DailyHours, Cost = settings.DailyCost, Currency = settings.Currency }
                    : d).ToArray()
            };

            await CommitDraftAsync(data);
        }

        Window.Populate(settings);
        _feedback.Notify(Strings.Current["PreferencesApplied"]);

        if (setup || start)
        {
            Window.Pages.SelectedIndex = 0;
        }

        if (start && !Session.Running)
        {
            await TrackAsync(TrackingCommand.Regular);
        }
    }

    private async Task SaveWorkAsync(CancellationToken token, bool checkpoint = false)
    {
        try
        {
            await SaveWorkCoreAsync(token, checkpoint);
        }
        catch (Exception error) when (IsExpected(error))
        {
            Session.Pause();
            _feedback.SaveFailed();
            throw;
        }
    }

    private void OnWorkSaved() => _feedback.Saved();
}
