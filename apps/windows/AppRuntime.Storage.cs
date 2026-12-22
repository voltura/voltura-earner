using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using VolturaEarner.Features.Settings;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Features.Reports;
using VolturaEarner.Ui;
using VolturaEarner.Platform;

namespace VolturaEarner;

internal sealed partial class AppRuntime
{
    private string JournalPath => _workStore.FilePath + ".active";
    private string PreviousPath => _workStore.FilePath + ".previous";
    private string Folder => Path.GetDirectoryName(_workStore.FilePath)!;

    private async Task PersistHistoryAsync(WorkData data, bool purge, CancellationToken token, bool erase = false)
    {
        if (purge)
        {
            await Task.Run(() =>
            {
                if (erase)
                {
                    foreach (var file in Directory.EnumerateFiles(Folder, "work.json.*.damaged"))
                    {
                        if (Path.GetFileName(file).Length == 50 && Guid.TryParseExact(Path.GetFileName(file)[10..^8], "N", out _))
                        {
                            File.Delete(file);
                        }
                    }
                }

                File.Delete(PreviousPath);
                File.Delete(JournalPath);
            }, token);
        }

        await _workStore.SaveAsync(data, true, purge
            ? null
            : PreviousPath, token);

        if (!purge)
        {
            await Task.Run(() => File.Delete(JournalPath), CancellationToken.None);
        }
    }

    private async Task<WorkData> LoadHistoryAsync(AppSettings settings)
    {
        WorkData? data;

        try
        {
            data = await _workStore.LoadAsync(!string.IsNullOrWhiteSpace(settings.WorkDirectory), _stop.Token);
        }
        catch (Exception error) when (IsExpected(error) && !_paths.Isolated)
        {
            var recovered = await RecoveryDialogAsync();

            if (recovered is null)
            {
                throw;
            }

            data = recovered;
        }

        if (data is null && !_paths.Isolated && await Task.Run(() => File.Exists(PreviousPath)))
        {
            data = await RecoveryDialogAsync() ?? throw new FileNotFoundException(_workStore.FilePath);
        }

        data ??= WorkData.Empty;

        if (_paths.Isolated)
        {
            return data;
        }

        using var journal = _workStore.Sibling(JournalPath);
        WorkData? checkpoint;
        WorkData merged;

        try
        {
            checkpoint = await journal.LoadAsync(_stop.Token);

            if (checkpoint is null)
            {
                return data;
            }

            merged = await Task.Run(() => HistoryRecovery.Merge(data, checkpoint));
        }
        catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException)
        {
            var damaged = DamagedPath();

            await Task.Run(() => File.Move(JournalPath, damaged));
            MessageBox.Show(Strings.Current["CouldNotLoadYourDataFilesAreUnchanged"] + Environment.NewLine + damaged, "Voltura Earner", MessageBoxButton.OK, MessageBoxImage.Warning);

            return data;
        }

        if (!ReferenceEquals(data, merged))
        {
            var entry = checkpoint.Entries[0];
            var choice = MessageBox.Show($"{Strings.Current["RecoverCheckpoint"]}\n{entry.Date:yyyy-MM-dd} · {entry.Task} · {ReportService.Duration(entry.TotalTicks)}", "Voltura Earner", MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (choice == MessageBoxResult.Yes)
            {
                await PersistHistoryAsync(merged, false, _stop.Token);

                return merged;
            }
        }

        await Task.Run(() => File.Delete(JournalPath), CancellationToken.None);

        return data;
    }

    private string DamagedPath() => _workStore.FilePath + "." + Guid.NewGuid().ToString("N") + ".damaged";
    private async Task<WorkData?> RecoveryDialogAsync()
    {
        var path = await ChooseStorageActionAsync(true);

        if (path is null)
        {
            return null;
        }

        var recovered = await ReadBackupAsync(path);

        if (MessageBox.Show(Strings.Current["RestoreConfirm"], "Voltura Earner", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return null;
        }
        // Keep the damaged original for manual recovery.

        await _workStore.SaveAsync(recovered, true, DamagedPath(), _stop.Token);

        return recovered;
    }

    private static async Task<WorkData> ReadBackupAsync(string path)
    {
        using var store = new JsonStore<WorkData>(path, data => data.Validate());

        return await store.LoadAsync() ?? throw new FileNotFoundException(path);
    }

    private static string Describe(WorkData data, string path)
    {
        var dates = data.Days.Select(d => d.Date).Order().ToArray();
        var info = new FileInfo(path);
        var size = info.Exists
            ? info.Length / 1048576d
            : 0;
        var start = dates.Length == 0
            ? "—"
            : $"{dates[0]:yyyy-MM-dd}";
        var end = dates.Length == 0
            ? "—"
            : $"{dates[^1]:yyyy-MM-dd}";

        return Strings.Current.Format("SavedRange", data.Entries.Length, size.ToString("N2", System.Globalization.CultureInfo.CurrentCulture), start, end);
    }

    private async Task<string?> ChooseStorageActionAsync(bool failure)
    {
        var text = Strings.Current;
        var panel = new StackPanel { Margin = new(18) };
        var dialog = new Window
        {
            Title = text["StorageTools"],
            Width = 450,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 600,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            WindowStartupLocation = failure
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner
        };

        dialog.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "WindowBrush");

        if (!failure)
        {
            dialog.Owner = Window;
        }

        WindowWorkAreaPlacement.ConstrainAndCenterOnFirstLoad(dialog);

        string? result = null;

        void Add(string key, Action action)
        {
            var button = new Button { Content = text[key], Margin = new(0, 5, 0, 0), Width = double.NaN };

            button.Click += (_, _) => action();
            panel.Children.Add(button);
        }

        void Select(string key)
        {
            result = key;
            dialog.Close();
        }

        var summary = failure
            ? text["CouldNotLoadYourDataFilesAreUnchanged"]
            : await Task.Run(() => Describe(Session.Snapshot().Data, _workStore.FilePath));

        panel.Children.Add(new TextBlock { Text = summary + Environment.NewLine + Folder, TextWrapping = TextWrapping.Wrap });

        if (!failure)
        {
            Add("Backup", () => Select("backup"));
            Add("Inspect", () => Select("inspect"));

            if (Session.Settings.SaveWorkLog)
            {
                Add("Archive", () => Select("archive"));
            }
        }

        if ((failure || Session.Settings.SaveWorkLog) && await Task.Run(() => File.Exists(PreviousPath)))
        {
            Add("Restore", () => Select(PreviousPath));
        }

        if (failure)
        {
            Add("Inspect", () => Select("inspect"));
        }

        Add("OpenDataFolder", () => Select("folder"));
        Add("Close", dialog.Close);
        dialog.ShowDialog();

        if (result == "folder")
        {
            Launch(Folder);

            return null;
        }

        if (result == "inspect")
        {
            var open = new OpenFileDialog { Filter = "Voltura Earner|*.earner;*.previous;*.json" };

            if (open.ShowDialog() != true)
            {
                return null;
            }

            var data = await ReadBackupAsync(open.FileName);
            var description = await Task.Run(() => Describe(data, open.FileName));
            var entries = await Task.Run(() => data.Entries.OrderByDescending(e => e.Date).Select(e => $"{e.Date:yyyy-MM-dd}   {e.Task}   {ReportService.Duration(e.TotalTicks)}   {e.Earned:N2} {e.Currency}").ToArray());
            var detail = new ListBox { ItemsSource = entries };
            var layout = new DockPanel();
            var review = new Window { Background = Window.Background, Foreground = Window.Foreground, Title = description, Content = layout, Width = 620, Height = 440, WindowStartupLocation = WindowStartupLocation.CenterScreen };

            if (!failure && Session.Settings.SaveWorkLog)
            {
                var restore = new Button { Content = text["Restore"], Width = double.NaN };

                DockPanel.SetDock(restore, Dock.Bottom);
                restore.Click += (_, _) => review.DialogResult = true;
                layout.Children.Add(restore);
            }

            layout.Children.Add(detail);
            WindowWorkAreaPlacement.ConstrainAndCenterOnFirstLoad(review);

            if (review.ShowDialog() == true && !failure)
            {
                await RestoreAsync(data, description);
            }

            return failure
                ? open.FileName
                : null;
        }

        return result;
    }

    private async Task RestoreAsync(WorkData restored, string summary)
    {
        if (Confirm(Strings.Current["RestoreConfirm"] + Environment.NewLine + summary, Strings.Current["Restore"], "\uE777"))
        {
            await CommitDraftAsync(restored);
            ClearUndo();
            await RefreshHistoryAsync();
        }
    }

    private async Task StorageToolsAsync()
    {
        if (Session.Running)
        {
            throw new InvalidOperationException(Strings.Current["PauseTrackingBeforeEditingHistory"]);
        }

        var action = await ChooseStorageActionAsync(false);

        if (action is null)
        {
            return;
        }

        var text = Strings.Current;

        if (action == PreviousPath)
        {
            var restored = await ReadBackupAsync(PreviousPath);
            var summary = await Task.Run(() => Describe(restored, PreviousPath));

            await RestoreAsync(restored, summary);

            return;
        }

        var source = (await Task.Run(Session.Snapshot)).Data;
        var backup = source;
        DateOnly? cutoff = null;

        if (action == "archive")
        {
            var calendar = new Calendar { SelectionMode = CalendarSelectionMode.SingleDate };
            var dialog = new Window { Title = text["Archive"], Owner = Window, Content = calendar, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.CenterOwner };

            calendar.SelectedDatesChanged += (_, _) => dialog.DialogResult = true;

            if (dialog.ShowDialog() != true || calendar.SelectedDate is not { } selected)
            {
                return;
            }

            cutoff = DateOnly.FromDateTime(selected);
            backup = await Task.Run(() => HistoryRecovery.Filter(source, d => d <= cutoff));
        }

        var save = new SaveFileDialog { FileName = $"Earner-{_clock.GetLocalNow():yyyy-MM-dd-HHmmss}.earner", OverwritePrompt = true, Filter = "Voltura Earner|*.earner", DefaultExt = ".earner" };

        if (save.ShowDialog(Window) != true)
        {
            return;
        }

        if (!string.Equals(Path.GetExtension(save.FileName), ".earner", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(save.FileName).Contains(':'))
        {
            throw new InvalidDataException(text["Backup"] + " (*.earner)");
        }

        using var store = new JsonStore<WorkData>(save.FileName, d => d.Validate());

        await store.SaveAsync(backup, true, _stop.Token);

        var verified = await ReadBackupAsync(save.FileName);

        if (!await Task.Run(() => verified.Entries.SequenceEqual(backup.Entries) && verified.Days.SequenceEqual(backup.Days)))
        {
            throw new InvalidDataException(text["UnsupportedOrInvalidWorkHistory"]);
        }

        if (cutoff.HasValue && backup.Entries.Length > 0 && Confirm($"{text["ArchiveConfirm"]}\n{cutoff:yyyy-MM-dd} · {backup.Entries.Length}", text["Archive"], "\uE74E"))
        {
            var remaining = await Task.Run(() => HistoryRecovery.Filter(source, d => d > cutoff));

            await CommitDraftAsync(remaining, purge: true);
            ClearUndo();
            await RefreshHistoryAsync();
        }

        MessageBox.Show(Window, save.FileName, text["Backup"]);
    }
}
