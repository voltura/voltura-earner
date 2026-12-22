namespace VolturaEarner.Features.Tracking;

public sealed partial class TrackingSession
{
    internal TimeSpan ActiveDuration
    {
        get
        {
            lock (_sync)
            {
                return _active is { } id
                    ? TimeSpan.FromTicks(_entries[id].TotalTicks)
                    : TimeSpan.Zero;
            }
        }
    }

    // Only trim the original, still-active segment. A power event or date boundary
    // while reviewing must never change a different session.
    internal bool RemoveIdle(Guid segment, TimeSpan idle, bool pause)
    {
        lock (_sync)
        {
            Settle();

            if (_active != segment || idle <= TimeSpan.Zero)
            {
                return false;
            }

            var entry = _entries[segment];
            var remaining = Math.Max(0, entry.TotalTicks - idle.Ticks);
            var regular = Math.Min(remaining, entry.RegularTicks);
            var extra = remaining - regular;
            var overtimeAmount = extra * entry.EffectiveOvertimeRate;

            _entries[segment] = entry with
            {
                RegularTicks = regular,
                OvertimeTicks = extra,
                Earned = (regular * entry.HourlyRate + overtimeAmount) / TimeSpan.TicksPerHour,
                OvertimeEarned = overtimeAmount / TimeSpan.TicksPerHour,
            };

            RefreshToday();
            Revision++;

            if (pause)
            {
                Pause();
            }

            return true;
        }
    }
}
