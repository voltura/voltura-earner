using System;
using System.Linq;
using VolturaEarner.Features.Settings;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Ui;

namespace VolturaEarner.Tests;

public sealed class WorkToolsTests
{
    [Fact]
    public void InactivityAndSystemShortcutAreOptIn()
    {
        var settings = new AppSettings();

        Assert.Equal(0, settings.IdleReviewMinutes);
        Assert.False(WorkToolsOptions.IsShortcut(settings.TimerShortcut));
        Assert.False(WorkToolsOptions.IsShortcut("AA"));
        Assert.False(WorkToolsOptions.IsShortcut(null));
        Assert.True(WorkToolsOptions.IsShortcut("Z"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemovingIdleAcrossBoundaryRestoresRegularTimeAndEarnings(bool pause)
    {
        var clock = new TestClock();
        var session = new TrackingSession(new() { DailyHours = 1, HourlyRate = 100, Overtime = OvertimePolicy.CustomRate, CustomOvertimeRate = 200 }, WorkData.Empty, clock);

        session.Start("Default task");
        clock.Advance(TimeSpan.FromMinutes(75));
        Assert.True(session.RemoveIdle(session.ActiveId!.Value, TimeSpan.FromMinutes(30), pause));
        Assert.Equal(!pause, session.Running);
        Assert.Equal(75m, session.Summary().Gross["USD"]);
        Assert.Equal(0, session.Summary().OvertimeTicks);
        clock.Advance(TimeSpan.FromMinutes(30));
        session.Pause();
        Assert.Equal(pause
            ? 75m
            : 150m, session.Snapshot().Data.Entries.Single().Earned);
        session.Snapshot().Data.Validate();
    }

    [Fact]
    public void StaleReviewCannotChangeAnotherSegment()
    {
        var clock = new TestClock();
        var session = new TrackingSession(new(), WorkData.Empty, clock);

        session.Start("Default task");

        var first = session.ActiveId!.Value;

        clock.Advance(TimeSpan.FromMinutes(15));
        session.Start("Default task");
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(session.RemoveIdle(first, TimeSpan.FromMinutes(15), true));
        Assert.True(session.Running);
        Assert.Equal(TimeSpan.FromMinutes(20).Ticks, session.Summary().RegularTicks);
    }
}
