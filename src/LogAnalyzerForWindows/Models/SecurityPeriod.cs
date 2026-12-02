namespace LogAnalyzerForWindows.Models;

/// <summary>
/// How far back the security dashboard reads; <see cref="Duration"/> is null for every event (useful for files).
/// </summary>
internal sealed record SecurityPeriod(string DisplayName, TimeSpan? Duration)
{
    public static IReadOnlyList<SecurityPeriod> All { get; } =
    [
        new("Last 24 hours", TimeSpan.FromDays(1)),
        new("Last 7 days", TimeSpan.FromDays(7)),
        new("Last 30 days", TimeSpan.FromDays(30)),
        new("All events", null)
    ];

    public override string ToString() => DisplayName;
}
