using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using VolturaEarner.Features.Settings;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Ui;

namespace VolturaEarner.Tests;

[Collection("WPF")]
public sealed class ProfessionalTrackingTests(WpfTestFixture fixture)
{
    [Fact]
    public void TaskChangeClosesOnlyTheAffectedSegmentAndCapturesUtcBoundaries()
    {
        var clock = new TestClock();
        var settings = new AppSettings
        {
            Tasks = ["Client", "Internal"],
            SelectedTask = "Client",
            HourlyRate = 150,
            TaskOverrides = new() { ["Client"] = new(75, "SEK", 110), ["Internal"] = new(0) }
        };
        var session = new TrackingSession(settings, WorkData.Empty, clock);
        var started = clock.Utc;

        session.Start("Client", true);
        clock.Advance(TimeSpan.FromMinutes(30));
        session.ApplySettings(settings with { Theme = "dark" }, true);
        Assert.Single(session.Snapshot().Data.Entries);
        clock.Advance(TimeSpan.FromMinutes(30));
        session.ApplySettings(settings with { SelectedTask = "Internal" }, true);
        Assert.True(session.Running);
        Assert.Equal(0, Assert.Single(session.ActiveCheckpoint()!.Entries).EffectiveOvertimeRate);
        clock.Advance(TimeSpan.FromMinutes(15));
        session.Pause();

        var entries = session.Snapshot().Data.Entries;

        Assert.Equal(2, entries.Length);
        Assert.Equal(110, entries[0].Earned);
        Assert.Equal(75, entries[0].HourlyRate);
        Assert.Equal("SEK", entries[0].Currency);
        Assert.Equal(started, entries[0].StartUtc);
        Assert.Equal(started.AddHours(1), entries[0].EndUtc);
        Assert.Equal(entries[0].EndUtc, entries[1].StartUtc);
        Assert.Equal(clock.Utc, entries[1].EndUtc);
        Assert.False(entries[0].IsManual);
        Assert.Equal(0, entries[1].Earned);
        Assert.Null(session.ActiveCheckpoint());
    }

    [Fact]
    public void InvalidOverrideCannotEnterTheSession()
    {
        var settings = new AppSettings { TaskOverrides = new() { ["Default task"] = new(-1) } };

        Assert.Throws<InvalidDataException>(settings.Validate);
    }

    [Theory]
    [InlineData("en-US", "1.5", "1,5")]
    [InlineData("de-DE", "1,5", "1.5")]
    public void AmbiguousNumbersCannotInflateHoursOrRates(string culture, string valid, string invalid)
    {
        var current = System.Globalization.CultureInfo.CurrentCulture;

        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
            Assert.True(EditorDialogs.TryAmount(valid, out var parsed));
            Assert.Equal(1.5m, parsed);
            Assert.False(EditorDialogs.TryAmount(invalid, out _));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = current;
        }
    }

    [Theory]
    [InlineData(200, 400, false)]
    [InlineData(250, 250, true)]
    public void EditingHoursRecalculatesExceptForAnExistingManualOverride(int earned, int expected, bool manual)
    {
        fixture.Run(() =>
        {
            var owner = new MainWindow();
            var entry = new WorkEntry(Guid.NewGuid(), new(2026, 9, 14), "Client", "USD", 100, TimeSpan.TicksPerHour * 2, 0, earned, 0, StartUtc: new TestClock().Utc, EndUtc: new TestClock().Utc.AddHours(2));

            owner.Show();
            _ = owner.Dispatcher.BeginInvoke(() =>
            {
                var dialog = Application.Current.Windows.OfType<Window>().Single(window => window.Owner == owner);

                try
                {
                    var panel = (StackPanel)((ScrollViewer)dialog.Content).Content;

                    panel.Children.OfType<TextBox>().ElementAt(2).Text = "4";
                    panel.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                finally
                {
                    if (dialog.IsVisible)
                    {
                        dialog.Close();
                    }
                }
            }, DispatcherPriority.ApplicationIdle);

            try
            {
                var edited = EditorDialogs.Entry(owner, new(), entry);

                Assert.NotNull(edited);
                Assert.Null(edited.StartUtc);
                Assert.Null(edited.EndUtc);
                Assert.Equal(expected, edited.Earned);
                Assert.Equal(manual, edited.IsManual);
                Assert.Equal(4 * TimeSpan.TicksPerHour, edited.RegularTicks);
            }
            finally
            {
                owner.Close();
            }
        });
    }
}
