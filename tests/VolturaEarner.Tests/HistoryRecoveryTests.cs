using System.Reflection;
using VolturaEarner.Features.Settings;
using VolturaEarner.Features.Tracking;

namespace VolturaEarner.Tests;

[Collection("WPF")]
public sealed class HistoryRecoveryTests(WpfTestFixture fixture, ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "VolturaEarner-tests", Guid.NewGuid().ToString("N"));
    private string PathToWork => Path.Combine(_root, "work.json");
    private static WorkData Sample(DateOnly date)
    {
        return new(1, [new(Guid.NewGuid(), date, "A", "USD", 1, TimeSpan.TicksPerHour, 0, 1, 0)], [new(date, 8, 2, "USD")]);
    }

    [Fact]
    public void MergeKeepsOnlyLatestVersionAndNeverCountsDowntime()
    {
        var checkpoint = Sample(new(2026, 1, 2));
        var baseline = Sample(new(2026, 1, 1));
        var merged = HistoryRecovery.Merge(baseline, checkpoint);

        Assert.Equal(2, merged.Entries.Length);
        Assert.Equal(TimeSpan.TicksPerHour * 2, merged.Entries.Sum(e => e.TotalTicks));
        Assert.Same(merged, HistoryRecovery.Merge(merged, checkpoint));

        var later = checkpoint with { Entries = [checkpoint.Entries[0] with { RegularTicks = TimeSpan.TicksPerHour * 2, Earned = 2 }] };
        var updated = HistoryRecovery.Merge(merged, later);

        Assert.Equal(2, updated.Entries.Length);
        Assert.Same(updated, HistoryRecovery.Merge(updated, checkpoint));
        Assert.Throws<InvalidDataException>(() => HistoryRecovery.Merge(baseline, merged));
    }

    [Fact]
    public async Task CheckpointWritesOnlyActiveSegmentAndFinalSaveRotatesBackup()
    {
        using var store = new JsonStore<WorkData>(PathToWork, d => d.Validate());
        var token = TestContext.Current.CancellationToken;
        var baseline = Sample(new(2026, 1, 1));

        await store.SaveAsync(baseline, token);

        var original = await File.ReadAllTextAsync(PathToWork, token);
        var clock = new TestClock();
        var runtime = await CreateAsync(clock, true);

        try
        {
            await RunAsync(() => runtime.ExecuteAsync("toggle"));
            clock.Advance(TimeSpan.FromMinutes(2));
            await RunAsync(() => Invoke(runtime, "CheckpointAsync"));
            Assert.Equal(original, await File.ReadAllTextAsync(PathToWork, token));

            using var journal = store.Sibling(PathToWork + ".active");

            Assert.Equal(TimeSpan.TicksPerMinute * 2, Assert.Single((await journal.LoadAsync(token))!.Entries).TotalTicks);
            await RunAsync(() => runtime.ExecuteAsync("toggle"));
            Assert.False(File.Exists(journal.FilePath));
            Assert.Equal(original, await File.ReadAllTextAsync(PathToWork + ".previous", token));
            Assert.Equal(2, (await store.LoadAsync(token))!.Entries.Length);
        }
        finally
        {
            await CloseAsync(runtime);
        }
    }

    [Fact]
    public async Task ResetWithHistoryDisabledOnlyRemovesPersistedDay()
    {
        var clock = new TestClock();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var old = Sample(today.AddDays(-1));
        var current = Sample(today);
        using var store = new JsonStore<WorkData>(PathToWork, d => d.Validate());
        var token = TestContext.Current.CancellationToken;

        await store.SaveAsync(HistoryRecovery.Merge(old, current), token);

        var runtime = await CreateAsync(clock, false);

        try
        {
            var privateEntry = Sample(today.AddDays(-2));

            await RunAsync(() => Invoke(runtime, "CommitDraftAsync", privateEntry, true, today, false));
            Assert.Equal(old.Entries, (await store.LoadAsync(token))!.Entries);
            Assert.Equal(privateEntry.Entries, runtime.Session.Snapshot().Data.Entries);
            Assert.False(File.Exists(PathToWork + ".previous"));
        }
        finally
        {
            await CloseAsync(runtime);
        }
    }

    [Fact]
    public async Task FailedEnableAndMoveCannotWritePrivateChangesToNewFolder()
    {
        var clock = new TestClock();
        var destination = Path.Combine(_root, "destination");
        var runtime = await CreateAsync(clock, false);
        var token = TestContext.Current.CancellationToken;

        try
        {
            fixture.Run(() => runtime.Session.Replace(Sample(new(2026, 1, 1))));

            var settings = runtime.Session.Settings with { SaveWorkLog = true, WorkDirectory = destination };
            using var block = File.OpenRead(Path.Combine(_root, "settings.json"));
            var failure = await Record.ExceptionAsync(() => RunAsync(() => Invoke(runtime, "SaveSettingsAsync", settings)));

            Assert.True(failure is IOException or UnauthorizedAccessException);

            using var copy = new JsonStore<WorkData>(Path.Combine(destination, "work.json"), d => d.Validate());

            Assert.Empty((await copy.LoadAsync(token))!.Entries);
            Assert.False(runtime.Session.Settings.SaveWorkLog);
        }
        finally
        {
            await CloseAsync(runtime);
        }
    }

    // Durations are observations, never machine-dependent pass criteria.
    [Theory]
    [InlineData(1_000)]
    [InlineData(10_000)]
    [InlineData(50_000)]
    public async Task CheckpointSizeIsIndependentOfHistory(int count)
    {
        var clock = new TestClock();
        var dates = Enumerable.Range(0, count / 10).Select(i => new DateOnly(2000, 1, 1).AddDays(i)).ToArray();
        using var store = new JsonStore<WorkData>(PathToWork, d => d.Validate());
        var token = TestContext.Current.CancellationToken;
        var synthetic = new WorkData(1,
            Enumerable.Range(0, count).Select(i => new WorkEntry(Guid.NewGuid(), dates[i / 10], "Development", "USD", 75, TimeSpan.TicksPerMinute * 30, 0, 37.5m, 0)).ToArray(),
            dates.Select(day => new WorkDay(day, 8, 2, "USD")).ToArray());

        await store.SaveAsync(synthetic, token);

        var original = new FileInfo(PathToWork);
        var bytes = original.Length;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var runtime = await CreateAsync(clock, true);
        var load = timer.ElapsedMilliseconds;

        try
        {
            await RunAsync(() => runtime.ExecuteAsync("toggle"));

            var measurements = new List<double>();

            for (var index = 0; index < 6; index++)
            {
                clock.Advance(TimeSpan.FromSeconds(30));
                timer.Restart();
                await RunAsync(() => Invoke(runtime, "CheckpointAsync"));

                if (index > 0)
                {
                    measurements.Add(timer.Elapsed.TotalMilliseconds);
                }
            }

            var journalBytes = new FileInfo(PathToWork + ".active").Length;

            Assert.InRange(journalBytes, 1, 2048);
            Assert.Equal(original.LastWriteTimeUtc, File.GetLastWriteTimeUtc(PathToWork));
            timer.Restart();
            await RunAsync(() => runtime.ExecuteAsync("toggle"));

            var pause = timer.ElapsedMilliseconds;

            Assert.False(File.Exists(PathToWork + ".active"));
            Assert.Equal(count + 1, (await store.LoadAsync(token))!.Entries.Length);
            output.WriteLine($"Storage benchmark: {count} records, {bytes} bytes, load {load} ms, journal {journalBytes} bytes, median of five {measurements.Order().ElementAt(2):F2} ms, pause {pause} ms, managed memory {GC.GetTotalMemory(false) / 1048576d:F1} MiB");
        }
        finally
        {
            await CloseAsync(runtime);
        }
    }

    private static Task Invoke(AppRuntime runtime, string method, params object[] args) =>
        (Task)typeof(AppRuntime).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(runtime, args)!;

    private async Task<AppRuntime> CreateAsync(TestClock clock, bool save)
    {
        using var settings = new JsonStore<AppSettings>(Path.Combine(_root, "settings.json"), s => s.Validate());

        await settings.SaveAsync(new() { SaveWorkLog = save, FirstRun = false }, TestContext.Current.CancellationToken);

        AppRuntime runtime = null!;

        await RunAsync(() =>
        {
            runtime = new(new(_root, false, true), clock);

            return runtime.InitializeAsync();
        });

        return runtime;
    }

    private async Task RunAsync(Func<Task> action)
    {
        Task work = Task.CompletedTask;

        fixture.Run(() => work = action());
        await work;
    }

    private async Task CloseAsync(AppRuntime runtime)
    {
        await RunAsync(() => runtime.DisposeAsync().AsTask());
        fixture.Run(() => runtime.Window.Close());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }
}
