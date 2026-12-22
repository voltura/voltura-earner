using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using VolturaEarner.Features.Reports;
using VolturaEarner.Platform;
using VolturaEarner.Ui;
using Button = System.Windows.Controls.Button;

namespace VolturaEarner;

internal sealed partial class AppRuntime
{
    private const int ShortcutId = 0x5645;
    private const int ShortcutMessage = 0x312;
    private HwndSource? _shortcutSource;
    private string? _registeredShortcut;
    private DispatcherTimer? _idleTimer;
    private Guid? _observedSegment;
    private TimeSpan _previousIdle;
    private bool _toolDialog;

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        internal uint Size;
        internal uint Tick;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetLastInputInfo(ref LastInput input);

    [LibraryImport("user32.dll")]
    private static partial int RegisterHotKey(nint handle, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll")]
    private static partial int UnregisterHotKey(nint handle, int id);

    private void ConfigureWorkTools()
    {
        if (_paths.Isolated || _disposed)
        {
            return;
        }

        var settings = Session.Settings;

        if (_registeredShortcut != settings.TimerShortcut)
        {
            ReleaseShortcut();

            if (WorkToolsOptions.IsShortcut(settings.TimerShortcut))
            {
                var handle = new WindowInteropHelper(Window).EnsureHandle();

                // Ctrl + Alt + Shift, ignoring auto-repeat. No keyboard hook.

                if (RegisterHotKey(handle, ShortcutId, 0x4007, settings.TimerShortcut[0]) != 0)
                {
                    _shortcutSource = HwndSource.FromHwnd(handle);
                    _shortcutSource.AddHook(ShortcutHook);
                    _registeredShortcut = settings.TimerShortcut;
                }
                else
                {
                    _ = Window.Dispatcher.InvokeAsync(() =>
                    {
                        if (!_disposed && _registeredShortcut is null)
                        {
                            Window.StatusText.Text = Strings.Current["ShortcutConflict"];
                            _tray?.ShowBalloonTip(5000, "Voltura Earner", Strings.Current["ShortcutConflict"], System.Windows.Forms.ToolTipIcon.Warning);
                        }
                    }, DispatcherPriority.Background);
                }
            }
        }

        if (settings.IdleReviewMinutes is > 0 and <= 1440)
        {
            _idleTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, CheckIdle, Window.Dispatcher);
            _idleTimer.Start();
        }
        else
        {
            _idleTimer?.Stop();
            _observedSegment = null;
        }
    }

    private void ReleaseShortcut()
    {
        if (_shortcutSource is { IsDisposed: false } source)
        {
            _ = UnregisterHotKey(source.Handle, ShortcutId);
            source.RemoveHook(ShortcutHook);
        }

        _shortcutSource = null;
        _registeredShortcut = null;
    }

    private void DisposeWorkTools()
    {
        _idleTimer?.Stop();
        ReleaseShortcut();
    }

    private bool ToolsAvailable => Initialized && !_commandBusy && !_disposed && !_closing && !_sessionEnding && !_toolDialog && !ComponentDispatcher.IsThreadModal;

    private nint ShortcutHook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == ShortcutMessage && wParam == ShortcutId)
        {
            handled = true;
            _ = Window.Dispatcher.InvokeAsync(UseShortcut);
        }

        return 0;
    }

    private async void UseShortcut()
    {
        if (!ToolsAvailable)
        {
            return;
        }

        try
        {
            var wasRunning = Session.Running;

            if (!wasRunning && Session.Settings.FirstRun)
            {
                Open();
                Window.Pages.SelectedIndex = 2;

                return;
            }

            await ExecuteAsync("toggle");

            if (wasRunning != Session.Running)
            {
                var state = Strings.Current[Session.Running
                    ? "Tracking"
                    : "Paused"];

                _tray?.ShowBalloonTip(2500, "Voltura Earner", $"{state} · {Session.Settings.SelectedTask}", System.Windows.Forms.ToolTipIcon.Info);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (IsExpected(error))
        {
            ReportError(Strings.Current["TheActionCouldNotComplete"], error);
        }
    }

    private async void CheckIdle(object? sender, EventArgs e)
    {
        if (!ToolsAvailable || Session.ActiveId is not { } id)
        {
            return;
        }

        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };

        if (GetLastInputInfo(ref input) == 0)
        {
            return;
        }

        var idle = TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - input.Tick));
        var previous = _previousIdle;
        var same = _observedSegment == id;

        _previousIdle = idle;
        _observedSegment = id;

        if (!same || idle >= previous || previous < TimeSpan.FromMinutes(Session.Settings.IdleReviewMinutes))
        {
            return;
        }

        Session.Settle();

        if (Session.ActiveId != id || Session.ActiveDuration < previous)
        {
            return;
        }

        var text = Strings.Current.Format("IdleQuestion", ReportService.Duration(previous.Ticks), Session.Settings.SelectedTask);
        var choice = ChooseWorkTool(text, "KeepIdle", "TrimContinue", "TrimPause");

        if (choice <= 0 || _disposed || _closing || _sessionEnding)
        {
            return;
        }

        try
        {
            _commandBusy = true;

            if (Session.RemoveIdle(id, previous, choice == 2))
            {
                await SaveWorkAsync();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (IsExpected(error))
        {
            Session.Pause();
            ReportError(Strings.Current["SaveFailedTrackingPausedStartToRetry"], error);
        }
        finally
        {
            _commandBusy = false;
            Refresh();
        }
    }

    private void ShowDayReview()
    {
        var strings = Strings.Current;
        var summary = Session.Summary();
        var today = Session.Today;
        var entries = Session.Snapshot().Data.Entries.Where(e => e.Date == today).ToArray();
        var lines = new List<string>
        {
            today.ToString("D", strings.Culture),
            strings.Format("DayCounts", entries.Select(e => e.Task).Distinct().Count(), entries.Length),
            "",
            $"{strings["TimeWorked"]}    {ReportService.Duration(summary.RegularTicks + summary.OvertimeTicks)}",
            $"{strings["Overtime"]}    {ReportService.Duration(summary.OvertimeTicks)}",
        };

        foreach (var (currency, net) in summary.Net)
        {
            var gross = summary.Gross.GetValueOrDefault(currency);

            lines.Add("");
            lines.Add($"{strings["Gross"]}    {gross:N2} {currency}");
            lines.Add($"{strings["DailyCost"]}    {gross - net:N2} {currency}");
            lines.Add($"{strings["Net"]}    {net:N2} {currency}");
        }

        switch (ChooseWorkTool(string.Join(Environment.NewLine, lines), "Close", "WorkLog", "ExportToday"))
        {
            case 1:
                Open();
                Window.ReviewToday();
                break;
            case 2:
                ActionRequested("export-today");
                break;
        }
    }

    private int ChooseWorkTool(string text, params string[] labels)
    {
        var panel = new StackPanel { Margin = new(20) };
        var dialog = new Window
        {
            Title = "Voltura Earner",
            Width = 430,
            MaxHeight = 600,
            Topmost = true,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel },
        };
        var result = -1;

        dialog.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "WindowBrush");
        WindowWorkAreaPlacement.ConstrainAndCenterOnFirstLoad(dialog);
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 16 });

        for (var index = 0; index < labels.Length; index++)
        {
            var value = index;
            var button = new Button { Content = Strings.Current[labels[index]], Margin = new(0, 10, 0, 0), IsCancel = index == 0, IsDefault = index == 0 };

            button.Click += (_, _) =>
            {
                result = value;
                dialog.Close();
            };

            panel.Children.Add(button);
        }

        _toolDialog = true;

        try
        {
            dialog.ShowDialog();

            return result;
        }
        finally
        {
            _toolDialog = false;
        }
    }
}


public partial class MainWindow
{
    internal void ReviewToday()
    {
        _selectedHistoryTask = null;
        _changingRange = true;

        try
        {
            PeriodChoice.SelectedIndex = (int)ReportPeriod.Today;
            _stride = ReportPeriod.Today;
        }
        finally
        {
            _changingRange = false;
        }

        Pages.SelectedIndex = 1;
    }
}
