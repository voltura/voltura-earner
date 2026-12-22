using System.Text.Json;
using System.Windows;
using VolturaEarner.Features.Settings;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Ui;

namespace VolturaEarner.Tests;

[Collection("WPF")]
public sealed class SetupTests(WpfTestFixture fixture)
{
    [Fact]
    public void LegacyEntriesDoNotGrowWithMissingTimestamps()
    {
        var old = new WorkEntry(Guid.NewGuid(), new(2026, 9, 14), "Design", "USD", 75, TimeSpan.TicksPerHour, 0, 75, 0);
        var json = JsonSerializer.Serialize(old);

        Assert.DoesNotContain("StartUtc", json, StringComparison.Ordinal);
        Assert.DoesNotContain("EndUtc", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ManualOverride", json, StringComparison.Ordinal);
        Assert.Equal(old, JsonSerializer.Deserialize<WorkEntry>(json));
    }

    [Fact]
    public void ManualIntervalsRespectTheWorkingDay()
    {
        var day = new DateOnly(2026, 9, 14);

        Assert.True(EditorDialogs.TryInterval(day, new(8, 30), TimeSpan.TicksPerHour, out var start, out var end));
        Assert.Equal(TimeSpan.FromHours(1), end - start);
        Assert.False(EditorDialogs.TryInterval(day, new(23, 30), TimeSpan.TicksPerHour, out _, out _));
        Assert.False(EditorDialogs.TryInterval(day, new(8, 30), 0, out _, out _));
    }

    [Fact]
    public async Task DiscreetOvertimeAndAutomaticPauseKeepFeedbackConsistent()
    {
        await WithRuntime(async (runtime, clock, root) =>
        {
            runtime.Window.RateInput.Text = "657";
            await runtime.ExecuteAsync("save-settings");
            await runtime.ExecuteAsync("live-privacy");
            await runtime.ExecuteAsync("start-overtime");
            clock.Advance(TimeSpan.FromMinutes(1));
            await runtime.RefreshLiveAsync();
            Assert.DoesNotContain("657", runtime.Window.StatusText.Text, StringComparison.Ordinal);
            await runtime.ExecuteAsync("toggle");
            await runtime.ExecuteAsync("toggle");
            await runtime.ExecuteAsync("pause-for-sleep");
            Assert.False(runtime.Session.Running);
            Assert.Contains(Strings.Current["Paused"], runtime.Window.StatusText.Text, StringComparison.Ordinal);
        });
    }

    internal static void Configured(string root)
    {
        var path = Path.Combine(root, "settings.json");

        if (!File.Exists(path))
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(path, JsonSerializer.Serialize(new AppSettings { FirstRun = false }));
        }
    }

    [Theory]
    [InlineData("toggle")]
    [InlineData("start-regular")]
    [InlineData("start-overtime")]
    public async Task FirstRunAndUnappliedRatesCannotStart(string command)
    {
        await WithRuntime(async (runtime, clock, root) =>
        {
            var window = runtime.Window;
            var session = runtime.Session;

            window.RateInput.Text = "75";
            window.FirstTask.Text = "Design";
            await runtime.ExecuteAsync(command);
            Assert.False(session.Running);
            Assert.Empty(session.Snapshot().Data.Entries);
            Assert.Equal(2, window.Pages.SelectedIndex);
            await runtime.ExecuteAsync("save-start");
            clock.Advance(TimeSpan.FromMinutes(12));
            Assert.True(session.Running);
            Assert.Equal(15m, session.Summary().Gross["USD"]);
            Assert.Equal("Design", session.Settings.SelectedTask);
            window.ThemeChoice.SelectedIndex = 2;
            await runtime.ExecuteAsync("save-settings");
            Assert.True(session.Running);
            Assert.Single(session.Snapshot().Data.Entries);
            window.RateInput.Text = "60";
            await runtime.ExecuteAsync("toggle");
            Assert.False(session.Running);
            await runtime.ExecuteAsync(command);
            Assert.False(session.Running);
            await runtime.ExecuteAsync("save-settings");
            await runtime.ExecuteAsync(command);
            Assert.True(session.Running);
            Assert.DoesNotContain(Strings.Current["Paused"], window.StatusText.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(60m, session.Snapshot().Data.Entries.Last().HourlyRate);
        });
    }

    [Fact]
    public async Task SaveRetryClearsFailureAndRetainsWork()
    {
        await WithRuntime(async (runtime, clock, root) =>
        {
            runtime.Window.RateInput.Text = "72";
            await runtime.ExecuteAsync("save-start");
            clock.Advance(TimeSpan.FromMinutes(1));
            await runtime.ExecuteAsync("toggle");

            var path = Path.Combine(root, "work.json");

            using (File.OpenRead(path))
            {
                await runtime.ExecuteAsync("toggle");
                clock.Advance(TimeSpan.FromMinutes(2));

                var failure = await Record.ExceptionAsync(() => runtime.ExecuteAsync("toggle"));

                Assert.True(failure is IOException or UnauthorizedAccessException);
                Assert.False(runtime.Session.Running);
                Assert.Equal(Visibility.Visible, runtime.Window.RetrySave.Visibility);
            }

            await runtime.ExecuteAsync("retry-save");
            Assert.Equal(Visibility.Collapsed, runtime.Window.RetrySave.Visibility);
            Assert.Equal(Strings.Current["SavedLocal"], runtime.Window.StatusText.Text);

            var data = JsonSerializer.Deserialize<WorkData>(File.ReadAllText(path))!;

            Assert.Equal(3 * TimeSpan.TicksPerMinute, data.Entries.Sum(e => e.TotalTicks));
        });
    }

    private async Task WithRuntime(Func<AppRuntime, TestClock, string, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), "VolturaEarner-tests", Guid.NewGuid().ToString("N"));
        Task run = Task.CompletedTask;

        fixture.Run(() => run = Exercise());
        await run;

        async Task Exercise()
        {
            var clock = new TestClock();
            var runtime = new AppRuntime(new(root, false, true), clock);

            runtime.Window.Opacity = 0;
            runtime.Window.ShowActivated = false;

            try
            {
                await runtime.InitializeAsync();
                await test(runtime, clock, root);
            }
            finally
            {
                await runtime.DisposeAsync();
                runtime.Window.Close();

                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }
    }
}
