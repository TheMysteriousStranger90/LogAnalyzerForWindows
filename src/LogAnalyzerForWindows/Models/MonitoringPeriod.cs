namespace LogAnalyzerForWindows.Models;

/// <summary>
/// How far back monitoring reads existing events.
/// </summary>
internal sealed record MonitoringPeriod(string DisplayName, TimeSpan Duration)
{
    public static IReadOnlyList<MonitoringPeriod> All { get; } =
    [
        new("Last hour", TimeSpan.FromHours(1)),
        new("Last 24 hours", TimeSpan.FromDays(1)),
        new("Last 3 days", TimeSpan.FromDays(3)),
        new("Last 7 days", TimeSpan.FromDays(7))
    ];

    public override string ToString() => DisplayName;
}
