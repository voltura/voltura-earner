using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using VolturaEarner.Features.Settings;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Features.Reports;
using VolturaEarner.Platform;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace VolturaEarner.Ui;

internal static class EditorDialogs
{
    private static Window Create(Window owner, string title, StackPanel content)
    {
        var window = new Window { Owner = owner, Title = title, Width = 440, MaxHeight = 760, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new ScrollViewer { Focusable = false, Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Background = (System.Windows.Media.Brush)owner.FindResource("WindowBrush") };

        WindowWorkAreaPlacement.ConstrainAndCenterOnFirstLoad(window);
        TooltipLifetime.Attach(window);

        return window;
    }
    private static TextBox Field(StackPanel panel, string label, string value)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 4) });

        var input = new TextBox { Text = value, MinHeight = 36, VerticalContentAlignment = VerticalAlignment.Center };

        System.Windows.Automation.AutomationProperties.SetName(input, label);
        panel.Children.Add(input);

        return input;
    }
    internal static AppSettings Tasks(Window owner, AppSettings settings)
    {
        var window = new TaskManagerWindow(settings) { Owner = owner };

        window.ShowDialog();

        return window.Result;
    }

    internal static bool TryAmount(string text, out decimal amount) =>
        decimal.TryParse(text, NumberStyles.Number & ~NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out amount);

    internal static void EditRates(Window owner, string task, Dictionary<string, TaskRates> rates)
    {
        var panel = new StackPanel { Margin = new(24) };
        var dialog = Create(owner, Strings.Current["TaskRates"].TrimEnd('…'), panel);
        var previous = rates.GetValueOrDefault(task);

        panel.Children.Add(new TextBlock { Text = task, TextWrapping = TextWrapping.Wrap, FontSize = 18, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = Strings.Current["TaskRatesHelp"], TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 8) });

        var hourly = Field(panel, Strings.Current["HourlyRate"], previous?.HourlyRate?.ToString(CultureInfo.CurrentCulture) ?? "");
        var extra = Field(panel, Strings.Current["OvertimeHourlyRate"], previous?.OvertimeRate?.ToString(CultureInfo.CurrentCulture) ?? "");
        var currency = Field(panel, Strings.Current["Currency"], previous?.Currency ?? "");
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 8) };
        var buttons = new WrapPanel();
        var save = new Button { Content = Strings.Current["SaveEntry"], IsDefault = true, Margin = new(0, 4, 8, 4) };

        panel.Children.Add(error);
        panel.Children.Add(buttons);
        buttons.Children.Add(save);
        buttons.Children.Add(new Button { Content = Strings.Current["Cancel"], IsCancel = true, Margin = new(0, 4, 0, 4) });
        save.Click += (_, _) =>
        {
            var label = currency.Text.Trim();

            if (!ReadRate(hourly.Text, out var regularRate) || !ReadRate(extra.Text, out var extraRate) || label.Length > 3 || label.Any(char.IsControl))
            {
                error.Text = Strings.Current["InvalidTaskRates"];

                return;
            }

            if (label.Length == 0 && regularRate is null && extraRate is null)
            {
                rates.Remove(task);
            }
            else
            {
                rates[task] = new(regularRate, label.Length == 0
                    ? null
                    : label, extraRate);
            }

            dialog.DialogResult = true;
        };

        dialog.ShowDialog();

        static bool ReadRate(string text, out decimal? rate)
        {
            rate = null;

            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }

            if (!TryAmount(text, out var value) || value is < 0 or > 1000000000m)
            {
                return false;
            }

            rate = value;

            return true;
        }
    }

    internal static WorkEntry? Entry(Window owner, AppSettings settings, WorkEntry? original, WorkEntry[]? history = null)
    {
        var panel = new StackPanel { Margin = new Thickness(24) };
        var window = Create(owner, original is null
            ? Strings.Current["AddWorkEntry"]
            : Strings.Current["EditWorkEntry"], panel);
        var date = Field(panel, Strings.Current["DateYyyyMMDd"], (original?.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        var task = Field(panel, Strings.Current["Task"], original?.Task ?? settings.SelectedTask);
        var regular = Field(panel, Strings.Current["RegularHours"], FormatHours(original?.RegularTicks ?? 0));
        var overtime = Field(panel, Strings.Current["OvertimeHours"], FormatHours(original?.OvertimeTicks ?? 0));
        var effective = settings.RatesFor(settings.SelectedTask);
        var rate = Field(panel, Strings.Current["HourlyRate"], (original?.HourlyRate ?? effective.HourlyRate).ToString(CultureInfo.CurrentCulture));
        var extraRate = Field(panel, Strings.Current["OvertimeHourlyRate"], (original?.EffectiveOvertimeRate ?? effective.OvertimeRate).ToString(CultureInfo.CurrentCulture));
        var currency = Field(panel, Strings.Current["Currency"], original?.Currency ?? effective.Currency);
        var preview = new TextBlock { Margin = new(0, 12, 0, 8), TextWrapping = TextWrapping.Wrap };
        var manual = new CheckBox { Content = new TextBlock { Text = Strings.Current["ManualOverride"], TextWrapping = TextWrapping.Wrap }, IsChecked = original?.IsManual == true };

        System.Windows.Automation.AutomationProperties.SetName(manual, Strings.Current["ManualOverride"]);
        panel.Children.Add(preview);
        panel.Children.Add(manual);

        var earned = Field(panel, Strings.Current["Gross"], original?.Earned.ToString(CultureInfo.CurrentCulture) ?? "");
        var clock = original?.StartUtc is null
            ? Field(panel, $"{Strings.Current["Start"]} (HH:mm)", "")
            : null;

        void RefreshPreview()
        {
            earned.IsEnabled = manual.IsChecked == true;
            preview.Text = Strings.Current["CalculatedGross"] + " · —";

            if (TryAmount(regular.Text, out var hours) && hours is >= 0 and <= 24 &&
                TryAmount(overtime.Text, out var extra) && extra is >= 0 and <= 24 && hours + extra <= 24 &&
                TryAmount(rate.Text, out var hourly) && hourly is >= 0 and <= 1000000000m &&
                TryAmount(extraRate.Text, out var overtimeHourly) && overtimeHourly is >= 0 and <= 1000000000m)
            {
                var gross = (ParseHours(regular.Text, hours, original?.RegularTicks) * hourly +
                    ParseHours(overtime.Text, extra, original?.OvertimeTicks) * overtimeHourly) / TimeSpan.TicksPerHour;

                preview.Text = $"{Strings.Current["CalculatedGross"]} · {gross:N2} {currency.Text}";

                if (!earned.IsEnabled)
                {
                    earned.Text = gross.ToString(CultureInfo.CurrentCulture);
                }
            }
        }

        foreach (var field in new[] { regular, overtime, rate, extraRate, currency })
        {
            field.TextChanged += (_, _) => RefreshPreview();
        }

        if (original is null)
        {
            task.TextChanged += (_, _) =>
            {
                var defaults = settings.RatesFor(task.Text.Trim());

                rate.Text = defaults.HourlyRate.ToString(CultureInfo.CurrentCulture);
                extraRate.Text = defaults.OvertimeRate.ToString(CultureInfo.CurrentCulture);
                currency.Text = defaults.Currency;
            };
        }

        string? draftAmount = null;

        manual.Checked += (_, _) =>
        {
            if (draftAmount is not null)
            {
                earned.Text = draftAmount;
            }

            RefreshPreview();
        };

        manual.Unchecked += (_, _) =>
        {
            draftAmount = earned.Text;
            RefreshPreview();
        };

        RefreshPreview();

        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 12) };

        panel.Children.Add(error);

        var buttons = new WrapPanel();

        panel.Children.Add(buttons);

        var save = new Button { Content = Strings.Current["SaveEntry"], Width = double.NaN, MinWidth = 160, IsDefault = true, Margin = new Thickness(0, 0, 10, 0) };
        var cancel = new Button { Content = Strings.Current["Cancel"], Width = double.NaN, MinWidth = 118, IsCancel = true };

        ButtonIcon.SetGlyph(save, "\uE74E");
        ButtonIcon.SetGlyph(cancel, "\uE711");
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);

        WorkEntry? result = null;

        save.Click += (_, _) =>
        {
            if (!DateOnly.TryParseExact(date.Text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || !TryAmount(regular.Text, out var hours) || !TryAmount(overtime.Text, out var extra) || !TryAmount(rate.Text, out var hourly) || hours is < 0 or > 24 || extra is < 0 or > 24 || hours + extra > 24 || hourly < 0 || hourly > 1000000000m)
            {
                error.Text = Strings.Current["CheckTheDateHours024TotalAndRate0OrMore"];

                return;
            }

            if (!TryAmount(extraRate.Text, out var overtimeHourly) || overtimeHourly < 0 || overtimeHourly > 1000000000m)
            {
                error.Text = Strings.Current["EnterAnOvertimeRateOf0OrMore"];

                return;
            }

            var regularTicks = ParseHours(regular.Text, hours, original?.RegularTicks);
            var overtimeTicks = ParseHours(overtime.Text, extra, original?.OvertimeTicks);

            if (regularTicks + overtimeTicks > TimeSpan.TicksPerDay)
            {
                error.Text = Strings.Current["CheckTheDateHours024TotalAndRate0OrMore"];

                return;
            }

            var regularAmount = regularTicks * hourly;
            var overtimeAmount = overtimeTicks * overtimeHourly;
            var calculated = (regularAmount + overtimeAmount) / TimeSpan.TicksPerHour;
            var amount = calculated;

            if (!TryAmount(earned.Text, out var entered) || entered is < 0 or > 24000000000m)
            {
                error.Text = Strings.Current["EnterEarningsOrLeaveBlankToCalculate"];

                return;
            }

            try
            {
                if (manual.IsChecked == true)
                {
                    amount = entered;
                }

                var overtimeEarned = manual.IsChecked != true
                    ? overtimeAmount / TimeSpan.TicksPerHour
                    : calculated > 0
                        ? amount * (overtimeAmount / TimeSpan.TicksPerHour) / calculated
                        : regularTicks + overtimeTicks > 0
                            ? amount * overtimeTicks / (regularTicks + overtimeTicks)
                            : 0;
                var samePeriod = original is not null && original.Date == day && original.TotalTicks == regularTicks + overtimeTicks;

                result = new(original?.Id ?? Guid.NewGuid(), day, task.Text.Trim(), currency.Text.Trim(), hourly, regularTicks, overtimeTicks, amount, Math.Min(amount, overtimeEarned), overtimeHourly, samePeriod
                    ? original?.StartUtc
                    : null, samePeriod
                        ? original?.EndUtc
                        : null, manual.IsChecked == true);

                if (original is not null && regularTicks == original.RegularTicks && overtimeTicks == original.OvertimeTicks && hourly == original.HourlyRate && overtimeHourly == original.EffectiveOvertimeRate && amount == original.Earned)
                {
                    result = result with { OvertimeEarned = original.OvertimeEarned };
                }

                if (clock is not null && !string.IsNullOrWhiteSpace(clock.Text))
                {
                    if (!TimeOnly.TryParseExact(clock.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
                        !TryInterval(day, time, result.TotalTicks, out var start, out var end))
                    {
                        error.Text = $"{Strings.Current["Start"]} (HH:mm) · {Strings.Current["CheckTheDateHours024TotalAndRate0OrMore"]}";

                        return;
                    }

                    var conflict = history?.FirstOrDefault(other => other.Id != result.Id && other.StartUtc < end && other.EndUtc > start);

                    if (conflict is not null)
                    {
                        error.Text = $"{Strings.Current["Overlap"]} · {conflict.Task} · {conflict.StartUtc?.ToLocalTime():t} – {conflict.EndUtc?.ToLocalTime():t}";

                        return;
                    }

                    result = result with { StartUtc = start, EndUtc = end };
                }

                result.Validate();
                window.DialogResult = true;
            }
            catch (InvalidDataException exception)
            {
                error.Text = exception.Message;
            }
        };

        return window.ShowDialog() == true
            ? result
            : null;
    }

    internal static bool TryInterval(DateOnly day, TimeOnly time, long ticks, out DateTimeOffset start, out DateTimeOffset end)
    {
        start = end = default;

        var local = day.ToDateTime(time);

        if (TimeZoneInfo.Local.IsInvalidTime(local) || TimeZoneInfo.Local.IsAmbiguousTime(local) || day == DateOnly.MinValue || day == DateOnly.MaxValue)
        {
            return false;
        }

        start = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();

        if (ticks <= 0 || ticks > DateTimeOffset.MaxValue.Ticks - start.Ticks)
        {
            return false;
        }

        end = start.AddTicks(ticks);

        return DateOnly.FromDateTime(end.AddTicks(-1).LocalDateTime) == day;
    }

    internal static string FormatHours(long ticks) => ((decimal)ticks / TimeSpan.TicksPerHour).ToString("0.####", CultureInfo.CurrentCulture);
    internal static long ParseHours(string text, decimal hours, long? original) => original.HasValue && text.Trim() == FormatHours(original.Value)
        ? original.Value
        : (long)(hours * TimeSpan.TicksPerHour);

    internal static WorkEntry? SelectEntry(Window owner, WorkLogGroup group, bool deleting)
    {
        var panel = new StackPanel { Margin = new(24) };
        var window = Create(owner, deleting
            ? Strings.Current["Delete"]
            : Strings.Current["EditWorkEntry"], panel);

        panel.Children.Add(new TextBlock { Text = group.Task, FontSize = 18, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = group.Date, Margin = new(0, 4, 0, 12) });

        var list = new ListBox { MinHeight = 120, MaxHeight = 320, SelectedIndex = 0 };

        foreach (var entry in group.Entries)
        {
            var text = $"{ReportService.Duration(entry.TotalTicks)} · {entry.Earned:N2} {entry.Currency}\n{Strings.Current["HourlyRate"]}: {entry.HourlyRate:0.##} · {Strings.Current["OvertimeHourlyRate"]}: {entry.EffectiveOvertimeRate:0.##}";

            if (entry.StartUtc is { } start && entry.EndUtc is { } end)
            {
                text = $"{start.ToLocalTime():T} – {end.ToLocalTime():T} · {text}";
            }

            list.Items.Add(new ListBoxItem { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, Tag = entry, Padding = new(10, 8, 10, 8) });
        }

        list.SelectedIndex = 0;
        panel.Children.Add(list);

        var actions = new WrapPanel { Margin = new(0, 16, 0, 0) };
        var confirm = new Button
        {
            Content = deleting
                ? Strings.Current["Delete"]
                : Strings.Current["EditMore"],
            MinWidth = 118,
            Margin = new(0, 0, 8, 8),
            IsDefault = true
        };
        var cancel = new Button { Content = Strings.Current["Cancel"], MinWidth = 118, IsCancel = true, Margin = new(0, 0, 0, 8) };

        ButtonIcon.SetGlyph(confirm, deleting
            ? "\uE74D"
            : "\uE70F");
        ButtonIcon.SetGlyph(cancel, "\uE711");
        confirm.Click += (_, _) =>
        {
            if (list.SelectedItem is not null)
            {
                window.DialogResult = true;
            }
        };

        actions.Children.Add(confirm);
        actions.Children.Add(cancel);
        panel.Children.Add(actions);

        return window.ShowDialog() == true
            ? (WorkEntry)((ListBoxItem)list.SelectedItem).Tag
            : null;
    }
}
