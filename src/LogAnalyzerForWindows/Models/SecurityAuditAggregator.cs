namespace LogAnalyzerForWindows.Models;

/// <summary>
/// Turns security events into the security dashboard's numbers, rankings and lists.
/// </summary>
internal static class SecurityAuditAggregator
{
    internal const int TopCount = 10;
    internal const int MaxListRows = 500;

    /// <summary>Up to this span the failed logons are counted per hour, beyond it per day.</summary>
    internal static readonly TimeSpan HourlyUpTo = TimeSpan.FromDays(2);

    private static readonly HashSet<string> SystemSids = new(StringComparer.OrdinalIgnoreCase)
    {
        "S-1-5-18", // SYSTEM
        "S-1-5-19", // LOCAL SERVICE
        "S-1-5-20"  // NETWORK SERVICE
    };

    private static readonly HashSet<string> SystemAccounts = new(StringComparer.OrdinalIgnoreCase)
    {
        "SYSTEM", "LOCAL SERVICE", "NETWORK SERVICE", "ANONYMOUS LOGON"
    };

    public static SecuritySummary Summarize(IReadOnlyList<SecurityEvent> events, TimeSpan? period)
    {
        ArgumentNullException.ThrowIfNull(events);

        var failed = events.Where(e => e.Kind == SecurityEventKind.FailedLogon).ToList();
        var remote = Newest(events.Where(e => e.Kind == SecurityEventKind.RemoteLogon));

        // Services and the system take special privileges all the time; only people are of interest.
        var privileges = Newest(events.Where(e => e.Kind == SecurityEventKind.SpecialPrivileges && !IsSystemAccount(e)));
        var changes = Newest(events.Where(e => e.Kind == SecurityEventKind.AccountChange));

        var span = period ?? (failed.Count > 0 ? failed.Max(e => e.Time) - failed.Min(e => e.Time) : TimeSpan.Zero);
        var isHourly = span <= HourlyUpTo;

        return new SecuritySummary(
            failed.Count,
            remote.Count,
            privileges.Count,
            changes.Count,
            Top(failed.Select(e => e.QualifiedAccount)),
            Top(failed.Select(e => e.IpAddress)),
            failed
                .GroupBy(e => isHourly ? Truncate(e.Time, TimeSpan.FromHours(1)) : e.Time.Date)
                .OrderBy(g => g.Key)
                .Select(g => new TimeSeriesPoint { Time = g.Key, Count = g.Count() })
                .ToList(),
            isHourly,
            remote.Take(MaxListRows).ToList(),
            privileges.Take(MaxListRows).ToList(),
            changes.Take(MaxListRows).ToList());
    }

    /// <summary>The system, service and machine accounts that are not people.</summary>
    internal static bool IsSystemAccount(SecurityEvent e) =>
        (e.AccountSid is { } sid && SystemSids.Contains(sid)) ||
        (e.Account is { } account &&
         (SystemAccounts.Contains(account) ||
          account.EndsWith('$') ||
          account.StartsWith("DWM-", StringComparison.OrdinalIgnoreCase) ||
          account.StartsWith("UMFD-", StringComparison.OrdinalIgnoreCase)));

    private static List<NameCount> Top(IEnumerable<string?> values) =>
        values
            .Where(v => !string.IsNullOrWhiteSpace(v) && v != "-")
            .GroupBy(v => v!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new NameCount(g.Key, g.Count()))
            .OrderByDescending(n => n.Count)
            .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .Take(TopCount)
            .ToList();

    private static List<SecurityEvent> Newest(IEnumerable<SecurityEvent> events) =>
        [.. events.OrderByDescending(e => e.Time)];

    private static DateTime Truncate(DateTime time, TimeSpan unit) =>
        new(time.Ticks - (time.Ticks % unit.Ticks), time.Kind);
}
