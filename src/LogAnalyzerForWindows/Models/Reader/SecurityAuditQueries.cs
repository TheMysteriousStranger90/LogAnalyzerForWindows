using System.Globalization;

namespace LogAnalyzerForWindows.Models.Reader;

/// <summary>
/// XPath queries for the Security log, narrow enough that the event log service does the filtering.
/// </summary>
internal static class SecurityAuditQueries
{
    /// <summary>Account, group membership, lockout, audit policy and log clearing events.</summary>
    internal static readonly int[] AccountChangeEventIds = [4720, 4722, 4724, 4725, 4726, 4728, 4732, 4740, 4756, 4719, 1102];

    public static string FailedLogons(TimeSpan? period) => $"*[System[EventID=4625{Within(period)}]]";

    /// <summary>Successful logons of type 10 (RemoteInteractive: remote desktop).</summary>
    public static string RemoteLogons(TimeSpan? period) =>
        $"*[System[EventID=4624{Within(period)}] and EventData[Data[@Name='LogonType']='10']]";

    /// <summary>Special privileges, without SYSTEM, LOCAL SERVICE and NETWORK SERVICE (the bulk of these events).</summary>
    public static string SpecialPrivileges(TimeSpan? period) =>
        $"*[System[EventID=4672{Within(period)}] and EventData[Data[@Name='SubjectUserSid']!='S-1-5-18' and " +
        "Data[@Name='SubjectUserSid']!='S-1-5-19' and Data[@Name='SubjectUserSid']!='S-1-5-20']]";

    public static string AccountChanges(TimeSpan? period) =>
        $"*[System[({string.Join(" or ", AccountChangeEventIds.Select(id => $"EventID={id.ToString(CultureInfo.InvariantCulture)}"))}){Within(period)}]]";

    private static string Within(TimeSpan? period) =>
        period is { } p
            ? $" and TimeCreated[timediff(@SystemTime) <= {((long)p.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)}]"
            : string.Empty;
}
