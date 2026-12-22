using System.Windows;
using System.Windows.Automation;
using VolturaEarner.Features.Settings;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Ui;

namespace VolturaEarner.Tests;

[Collection("WPF")]
public sealed class LiveSummaryTests(WpfTestFixture fixture)
{
    [Fact]
    public void PrivacyMasksRatesTooltipsAndForecastWhileKeepingTaskAccessible()
    {
        fixture.Run(() =>
        {
            var settings = new AppSettings { HourlyRate = 789, DailyCost = 25, ShowMilestones = true };
            var session = new TrackingSession(settings, WorkData.Empty);
            var view = new LiveEarningsView();

            view.Populate(settings);
            view.Render(session);
            Assert.Equal($"{0:N2} USD", view.NetEarnings.Text);
            session.Start(settings.SelectedTask);
            view.Render(session);
            Assert.NotEmpty(view.Forecast.Text);
            view.SetMinimalView(true);
            view.Discreet = true;
            view.Render(session);
            Assert.Equal("••••", view.NetEarnings.Text);
            Assert.DoesNotContain("789", view.TargetText.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("USD", Assert.IsType<string>(view.NetEarnings.ToolTip), StringComparison.Ordinal);
            Assert.Contains(settings.SelectedTask, AutomationProperties.GetHelpText(view.NetEarnings), StringComparison.Ordinal);
            Assert.Empty(view.Forecast.Text);
            view.SetSaveFailure(true);
            Assert.Equal(Visibility.Visible, view.RetrySave.Visibility);
            view.SetSaveFailure(false);
            Assert.Equal(Visibility.Collapsed, view.RetrySave.Visibility);
        });
    }

    [Fact]
    public void EstimateHonorsRemainingTimeAndZeroRate()
    {
        fixture.Run(() =>
        {
            Assert.Empty(LiveEarningsView.Estimate(-100, 100, 0, TimeSpan.TicksPerHour, "USD"));
            Assert.Contains("00:30:00", LiveEarningsView.Estimate(-50, 100, 100, TimeSpan.TicksPerHour, "USD"), StringComparison.Ordinal);
            Assert.DoesNotContain("00:30:00", LiveEarningsView.Estimate(-50, 100, 100, TimeSpan.TicksPerMinute, "USD"), StringComparison.Ordinal);
        });
    }
}
