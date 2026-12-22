using System.Globalization;
using MiniExcelLibs;
using VolturaEarner.Features.Tracking;
using VolturaEarner.Features.Localization;

namespace VolturaEarner.Features.Reports;

public enum ReportPeriod { Today, Week, Month, Year, All, Yesterday, LastWeek, LastMonth, LastYear, Custom }

public static class ReportService
{
    public static bool Includes(DateOnly date, DateOnly today, ReportPeriod period, DayOfWeek firstDay)
    {
        return ReportRange.For(today, period, firstDay).Contains(date);
    }

    public static string Duration(long ticks)
    {
        var seconds = ticks / TimeSpan.TicksPerSecond;

        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }

    public static WorkEntry[] Select(WorkData data, DateOnly today, ReportPeriod period, DayOfWeek firstDay) => data.Entries.Where(e => Includes(e.Date, today, period, firstDay)).OrderByDescending(e => e.Date).ThenBy(e => e.Task, StringComparer.CurrentCulture).ToArray();

    public static Task<string> ExportAsync(WorkData data, DateOnly today, ReportPeriod period, CultureInfo culture, string path, CancellationToken token = default) =>
        ExportAsync(data, today, period, culture, path, "en", token);

    public static Task<string> ExportAsync(WorkData data, DateOnly today, ReportPeriod period, CultureInfo culture, string path, string languageId, CancellationToken token = default) =>
        ExportAsync(data, today, period, culture, path, languageId, true, token: token);

    public static Task<string> ExportAsync(WorkData data, DateOnly today, ReportPeriod period, CultureInfo culture, string path, string languageId, bool overwrite, ReportRange? selection = null, CancellationToken token = default) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();

        if (!string.Equals(Path.GetExtension(path), ".xlsx", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Contains(':'))
        {
            throw new InvalidDataException(VolturaEarner.Ui.Strings.Current["ExcelWorkbookXlsxXlsx"]);
        }

        var language = LanguageCatalog.Resolve(languageId, culture);
        var text = language.Entries;
        var displayCulture = CultureInfo.GetCultureInfo(language.CultureName);
        var range = selection ?? ReportRange.For(today, period, culture.DateTimeFormat.FirstDayOfWeek);

        data = range.Filter(data);

        var entries = Select(data, today, ReportPeriod.All, culture.DateTimeFormat.FirstDayOfWeek);
        var rows = entries.Select(e => new ExportRow
        {
            Task = e.Task,
            Date = e.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Day = e.Date.ToString("dddd", displayCulture),
            Earned = Math.Round(e.Earned, 2, MidpointRounding.AwayFromZero),
            Currency = e.Currency,
            Time = Duration(e.TotalTicks),
            Hours = Math.Round((decimal)e.TotalTicks / TimeSpan.TicksPerHour, 4),
            Seconds = Math.Round((decimal)e.TotalTicks / TimeSpan.TicksPerSecond, 3),
            RegularHours = Math.Round((decimal)e.RegularTicks / TimeSpan.TicksPerHour, 4),
            OvertimeHours = Math.Round((decimal)e.OvertimeTicks / TimeSpan.TicksPerHour, 4),
            OvertimeEarned = Math.Round(e.OvertimeEarned, 2, MidpointRounding.AwayFromZero),
            HourlyRate = e.HourlyRate,
            OvertimeHourlyRate = e.EffectiveOvertimeRate,
        }).ToList();
        var days = data.Days.Where(d => d.Cost > 0).ToArray();

        foreach (var currency in entries.Select(e => e.Currency).Concat(days.Select(d => d.Currency)).Distinct(StringComparer.Ordinal))
        {
            var group = entries.Where(e => e.Currency == currency).ToArray();
            var gross = group.Sum(e => e.Earned);
            var cost = days.Where(d => d.Currency == currency).Sum(d => d.Cost);

            rows.Add(new ExportRow
            {
                Task = text["Total"],
                Currency = currency,
                Earned = Math.Round(gross, 2, MidpointRounding.AwayFromZero),
                DailyCost = range.Task == null
                    ? cost
                    : null,
                Net = range.Task == null
                    ? Math.Round(gross - cost, 2, MidpointRounding.AwayFromZero)
                    : null,
                Time = Duration(group.Sum(e => e.TotalTicks)),
                Hours = Math.Round((decimal)group.Sum(e => e.TotalTicks) / TimeSpan.TicksPerHour, 4),
                Seconds = Math.Round((decimal)group.Sum(e => e.TotalTicks) / TimeSpan.TicksPerSecond, 3),
                RegularHours = Math.Round((decimal)group.Sum(e => e.RegularTicks) / TimeSpan.TicksPerHour, 4),
                OvertimeHours = Math.Round((decimal)group.Sum(e => e.OvertimeTicks) / TimeSpan.TicksPerHour, 4),
                OvertimeEarned = Math.Round(group.Sum(e => e.OvertimeEarned), 2, MidpointRounding.AwayFromZero)
            });
        }

        var directory = Path.GetDirectoryName(path)!;

        Directory.CreateDirectory(directory);

        var pending = Path.Combine(directory, ".earner-export-" + Guid.NewGuid().ToString("N") + ".xlsx");

        try
        {
            var localized = rows.Select(row => new Dictionary<string, object?>
            {
                [text["Task"]] = row.Task,
                [text["Date"]] = row.Date,
                [text["Day"]] = row.Day,
                [text["Earned"]] = row.Earned,
                [text["Currency"]] = row.Currency,
                [text["Time"]] = row.Time,
                [text["Hours"]] = row.Hours,
                [text["Seconds"]] = row.Seconds,
                [text["RegularHours"]] = row.RegularHours,
                [text["OvertimeHours"]] = row.OvertimeHours,
                [text["OvertimeEarnings"]] = row.OvertimeEarned,
                [text["DailyCost"]] = row.DailyCost,
                [text["Net"]] = row.Net,
                [text["HourlyRate"]] = row.HourlyRate,
                [text["OvertimeHourlyRate"]] = row.OvertimeHourlyRate,
            }).ToArray();

            // Keep the original first worksheet compatible with existing invoice imports.
            var book = new Dictionary<string, object>
            {
                [text["WorkLog"]] = localized,
                [text["ReportSummary"]] = SummaryRows(entries, days, range, text),
                [text["DailyTotals"]] = DailyRows(entries, days, range, text),
                [text["ByTask"]] = entries.GroupBy(e => (e.Task, e.Currency)).Select(group => new Dictionary<string, object?>
                {
                    [text["Task"]] = group.Key.Task,
                    [text["Currency"]] = group.Key.Currency,
                    [text["Time"]] = Duration(group.Sum(e => e.TotalTicks)),
                    [text["RegularHours"]] = Math.Round(group.Sum(e => (decimal)e.RegularTicks) / TimeSpan.TicksPerHour, 4),
                    [text["OvertimeHours"]] = Math.Round(group.Sum(e => (decimal)e.OvertimeTicks) / TimeSpan.TicksPerHour, 4),
                    [text["Gross"]] = Math.Round(group.Sum(e => e.Earned), 2, MidpointRounding.AwayFromZero)
                }).ToArray(),
                [text["Sessions"]] = entries.Select((entry, index) => new Dictionary<string, object?>(localized[index])
                {
                    [text["Start"]] = entry.StartUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                    [text["EndTime"]] = entry.EndUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                    [text["ManualOverride"]] = entry.IsManual,
                    [text["Earned"]] = entry.Earned,
                    [text["OvertimeEarnings"]] = entry.OvertimeEarned
                }).ToArray()
            };
            var config = new MiniExcelLibs.OpenXml.OpenXmlConfiguration { FreezeRowCount = 1, AutoFilter = true, FastMode = true, EnableAutoWidth = true, MinWidth = 12, MaxWidth = 48 };

            await MiniExcel.SaveAsAsync(pending, book, excelType: ExcelType.XLSX, configuration: config, cancellationToken: token);
            token.ThrowIfCancellationRequested();

            if (!overwrite)
            {
                var name = Path.GetFileNameWithoutExtension(path);

                for (var suffix = 2; File.Exists(path); suffix++)
                {
                    token.ThrowIfCancellationRequested();
                    path = Path.Combine(directory, $"{name}-{suffix}.xlsx");
                }
            }

            File.Move(pending, path, overwrite);

            return path;
        }
        finally
        {
            if (File.Exists(pending))
            {
                File.Delete(pending);
            }
        }
    }, token);

    private static Dictionary<string, object?>[] DailyRows(WorkEntry[] entries, WorkDay[] days, ReportRange range, IReadOnlyDictionary<string, string> text)
    {
        var grouped = entries.ToLookup(e => e.Date);
        var costs = days.ToLookup(d => d.Date);

        return entries.Select(e => e.Date).Concat(days.Select(d => d.Date)).Distinct().OrderDescending()
            .SelectMany(day => SummaryRows(grouped[day].ToArray(), costs[day].ToArray(), new(day, day, range.Task), text)).ToArray();
    }

    private static Dictionary<string, object?>[] SummaryRows(WorkEntry[] entries, WorkDay[] days, ReportRange range, IReadOnlyDictionary<string, string> text)
    {
        var grouped = entries.ToLookup(e => e.Currency);
        var costs = days.ToLookup(d => d.Currency);

        return grouped.Select(g => g.Key).Concat(costs.Select(g => g.Key)).Distinct().Select(currency =>
        {
            var group = grouped[currency];
            var gross = group.Sum(e => e.Earned);
            var cost = costs[currency].Sum(d => d.Cost);

            return new Dictionary<string, object?>
            {
                [text["Date"]] = range.Label.Length == 0
                    ? text["AllHistory"]
                    : range.Label,
                [text["Task"]] = range.Task ?? text["AllTasks"],
                [text["Currency"]] = currency,
                [text["Time"]] = Duration(group.Sum(e => e.TotalTicks)),
                [text["RegularHours"]] = Math.Round(group.Sum(e => (decimal)e.RegularTicks) / TimeSpan.TicksPerHour, 4),
                [text["OvertimeHours"]] = Math.Round(group.Sum(e => (decimal)e.OvertimeTicks) / TimeSpan.TicksPerHour, 4),
                [text["Gross"]] = Math.Round(gross, 2, MidpointRounding.AwayFromZero),
                [text["DailyCost"]] = range.Task == null
                    ? cost
                    : null,
                [text["Net"]] = range.Task == null
                    ? Math.Round(gross - cost, 2, MidpointRounding.AwayFromZero)
                    : null
            };
        }).ToArray();
    }
}

public sealed class ExportRow
{
    public string Task { get; init; } = "";
    public string Date { get; init; } = "";
    public string Day { get; init; } = "";
    public decimal Earned { get; init; }
    public string Currency { get; init; } = "";
    public string Time { get; init; } = "";
    public decimal Hours { get; init; }
    public decimal Seconds { get; init; }
    public decimal RegularHours { get; init; }
    public decimal OvertimeHours { get; init; }
    public decimal OvertimeEarned { get; init; }
    public decimal? DailyCost { get; init; }
    public decimal? Net { get; init; }
    public decimal? HourlyRate { get; init; }
    public decimal? OvertimeHourlyRate { get; init; }
}
