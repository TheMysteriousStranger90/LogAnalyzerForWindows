namespace LogAnalyzerForWindows.Models;

/// <summary>
/// What the security dashboard shows, computed by <see cref="SecurityAuditAggregator"/>.
/// </summary>
internal sealed record SecuritySummary(
    int FailedLogons,
    int RemoteLogons,
    int PrivilegeUses,
    int AccountChanges,
    IReadOnlyList<NameCount> TopFailedAccounts,
    IReadOnlyList<NameCount> TopFailedAddresses,
    IReadOnlyList<TimeSeriesPoint> FailedLogonsOverTime,
    bool IsHourly,
    IReadOnlyList<SecurityEvent> RemoteLogonList,
    IReadOnlyList<SecurityEvent> PrivilegeUseList,
    IReadOnlyList<SecurityEvent> AccountChangeList);
