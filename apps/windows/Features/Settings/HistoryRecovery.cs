using VolturaEarner.Features.Tracking;

namespace VolturaEarner.Features.Settings;

internal static class HistoryRecovery
{
    internal static WorkData Filter(WorkData source, Func<DateOnly, bool> keep) =>
        new(1, source.Entries.Where(e => keep(e.Date)).ToArray(), source.Days.Where(d => keep(d.Date)).ToArray());

    internal static WorkData Merge(WorkData source, WorkData checkpoint)
    {
        checkpoint.Validate();

        if (checkpoint.Entries.Length != 1 || checkpoint.Days.Length != 1)
        {
            throw new InvalidDataException(Ui.Strings.Current["UnsupportedOrInvalidWorkHistory"]);
        }

        var active = checkpoint.Entries[0];
        var existing = source.Entries.FirstOrDefault(e => e.Id == active.Id);

        if (existing is not null && existing.TotalTicks >= active.TotalTicks)
        {
            return source;
        }

        var merged = new WorkData(1, [.. source.Entries.Where(e => e.Id != active.Id), active], [.. source.Days.Where(d => d.Date != active.Date), checkpoint.Days[0]]);

        merged.Validate();

        return merged;
    }
}
