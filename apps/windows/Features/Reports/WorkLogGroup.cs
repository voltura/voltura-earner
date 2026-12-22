using VolturaEarner.Ui;
using System.Globalization;
using VolturaEarner.Features.Tracking;

namespace VolturaEarner.Features.Reports;

internal sealed record WorkLogGroup(DateOnly Day, string Task, WorkEntry[] Entries)
{
    public string Date => Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string Duration => ReportService.Duration(Entries.Sum(entry => entry.TotalTicks));
    public string Overtime => ReportService.Duration(Entries.Sum(entry => entry.OvertimeTicks));
    public string Amount => string.Join(" · ", Entries.GroupBy(entry => entry.Currency, StringComparer.Ordinal).Select(group => $"{group.Sum(entry => entry.Earned):N2} {group.Key}"));

    public string TaskLabel => Entries.Length > 1
        ? $"{Task} ({Entries.Length})"
        : Task;
    public string SessionSummary
    {
        get
        {
            var rates = Entries.Select(e => (e.HourlyRate, e.EffectiveOvertimeRate, e.Currency)).Distinct().Count();

            return $"{Strings.Current["Sessions"]} {Entries.Length}" + (rates > 1
                ? $" · {Strings.Current.Format("RateCount", rates)}"
                : "");
        }
    }
    public override string ToString() => $"{Date}, {Task}, {Strings.Current["Time"]} {Duration}, {Strings.Current["Overtime"]} {Overtime}, {Strings.Current["Gross"]} {Amount}, {SessionSummary}";
    public IEnumerable<string> Details => Entries.Select(e =>
    {
        var clock = e.StartUtc.HasValue
            ? $"{e.StartUtc?.ToLocalTime():T} – {e.EndUtc?.ToLocalTime():T} · "
            : "";
        var rates = $"{Strings.Current["HourlyRate"]} {e.HourlyRate:N2} {e.Currency} · {Strings.Current["OvertimeHourlyRate"]} {e.EffectiveOvertimeRate:N2} {e.Currency}";

        return $"{clock}{ReportService.Duration(e.TotalTicks)} · {e.Earned:N2} {e.Currency} · {rates} {(e.IsManual
            ? Strings.Current["ManualOverride"]
            : "")}";
    });
    internal static WorkLogGroup[] Create(IEnumerable<WorkEntry> entries) => entries
        .GroupBy(entry => (entry.Date, entry.Task))
        .OrderByDescending(group => group.Key.Date)
        .ThenBy(group => group.Key.Task, StringComparer.CurrentCulture)
        .Select(group => new WorkLogGroup(group.Key.Date, group.Key.Task, group.ToArray()))
        .ToArray();
}
