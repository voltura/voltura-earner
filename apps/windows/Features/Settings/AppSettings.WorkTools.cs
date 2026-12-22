namespace VolturaEarner.Features.Settings;

public sealed partial record AppSettings
{
    public int IdleReviewMinutes { get; init; }
    public string TimerShortcut { get; init; } = "";
}
