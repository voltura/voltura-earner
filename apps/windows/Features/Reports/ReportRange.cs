using System.Globalization;
using VolturaEarner.Features.Tracking;

namespace VolturaEarner.Features.Reports;

public sealed record ReportRange(DateOnly From, DateOnly Through, string? Task = null)
{
    public static ReportRange For(DateOnly day, ReportPeriod period, DayOfWeek first)
    {
        static DateOnly Shift(DateOnly d, int days) => DateOnly.FromDayNumber(Math.Clamp(d.DayNumber + days, 0, DateOnly.MaxValue.DayNumber));

        var monday = day.DayNumber - ((7 + (int)day.DayOfWeek - (int)first) % 7);
        var month = new DateOnly(day.Year, day.Month, 1);
        var year = new DateOnly(day.Year, 1, 1);
        var week = period == ReportPeriod.LastWeek
            ? monday - 7
            : monday;

        return period switch
        {
            ReportPeriod.Today => new(day, day),
            ReportPeriod.Yesterday => new(Shift(day, -1), Shift(day, -1)),
            ReportPeriod.Week or ReportPeriod.LastWeek => new(Shift(DateOnly.MinValue, week), Shift(DateOnly.MinValue, week + 6)),
            ReportPeriod.Month => new(month, new(day.Year, day.Month, DateTime.DaysInMonth(day.Year, day.Month))),
            ReportPeriod.LastMonth when month > DateOnly.MinValue => new(month.AddMonths(-1), month.AddDays(-1)),
            ReportPeriod.Year => new(year, new(day.Year, 12, 31)),
            ReportPeriod.LastYear when day.Year > 1 => new(year.AddYears(-1), year.AddDays(-1)),
            ReportPeriod.All => new(DateOnly.MinValue, DateOnly.MaxValue),
            _ => new(day, day)
        };
    }

    public ReportRange Shift(int step, ReportPeriod period)
    {
        if (period == ReportPeriod.All)
        {
            return this;
        }

        var months = period switch { ReportPeriod.Month or ReportPeriod.LastMonth => 1, ReportPeriod.Year or ReportPeriod.LastYear => 12, _ => 0 };

        try
        {
            if (months > 0)
            {
                var from = From.AddMonths(months * step);
                var through = Through.AddMonths(months * step);

                return new(from, new(through.Year, through.Month, DateTime.DaysInMonth(through.Year, through.Month)), Task);
            }

            var days = step * (Through.DayNumber - From.DayNumber + 1);

            return new(From.AddDays(days), Through.AddDays(days), Task);
        }
        catch (ArgumentOutOfRangeException)
        {
            return this;
        }
    }

    public bool Contains(DateOnly date) => date >= From && date <= Through;
    public WorkData Filter(WorkData data)
    {
        var entries = data.Entries.Where(e => Contains(e.Date) && (Task == null || e.Task == Task)).ToArray();
        // Costs belong to days, never allocate them to individual tasks.

        return new(1, entries, Task == null
            ? data.Days.Where(d => Contains(d.Date)).ToArray()
            : []);
    }
    public string Label => From == DateOnly.MinValue && Through == DateOnly.MaxValue
        ? ""
        : From == Through
            ? From.ToString("d", CultureInfo.CurrentCulture)
            : $"{From:d} – {Through:d}";
}
