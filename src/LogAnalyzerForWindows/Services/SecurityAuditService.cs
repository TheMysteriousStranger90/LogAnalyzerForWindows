using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Models.Reader;

namespace LogAnalyzerForWindows.Services;

/// <inheritdoc cref="ISecurityAuditService"/>
[SupportedOSPlatform("windows")]
internal sealed partial class SecurityAuditService(ILogger<SecurityAuditService> logger) : ISecurityAuditService
{
    /// <summary>At most this many events are read per query (the newest).</summary>
    internal const int MaxEventsPerQuery = 50_000;

    private const string SecurityLogName = "Security";

    private static readonly string[] LogonFields =
        ["TargetUserName", "TargetDomainName", "TargetUserSid", "IpAddress", "WorkstationName", "Status", "SubStatus"];

    private static readonly string[] PrivilegeFields = ["SubjectUserName", "SubjectDomainName", "SubjectUserSid"];

    private static readonly string[] ChangeFields =
        ["TargetUserName", "TargetDomainName", "MemberName", "MemberSid", "SubjectUserName"];

    public Task<SecurityAuditResult> ReadAsync(
        string? filePath,
        TimeSpan? period,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Read(filePath, period, cancellationToken), cancellationToken);

    private SecurityAuditResult Read(string? filePath, TimeSpan? period, CancellationToken cancellationToken)
    {
        var events = new List<SecurityEvent>();
        var limitReached = false;

        limitReached |= ReadQuery(filePath, SecurityAuditQueries.FailedLogons(period), LogonFields,
            (r, v) => ToLogon(SecurityEventKind.FailedLogon, r, v), events, cancellationToken);
        limitReached |= ReadQuery(filePath, SecurityAuditQueries.RemoteLogons(period), LogonFields,
            (r, v) => ToLogon(SecurityEventKind.RemoteLogon, r, v), events, cancellationToken);
        limitReached |= ReadQuery(filePath, SecurityAuditQueries.SpecialPrivileges(period), PrivilegeFields,
            ToPrivilegeUse, events, cancellationToken);
        limitReached |= ReadQuery(filePath, SecurityAuditQueries.AccountChanges(period), ChangeFields,
            ToAccountChange, events, cancellationToken);

        LogRead(logger, events.Count, filePath is null ? SecurityLogName : Path.GetFileName(filePath), limitReached);
        return new SecurityAuditResult(events, limitReached);
    }

    /// <returns>Whether the limit was reached.</returns>
    private static bool ReadQuery(
        string? filePath,
        string xpath,
        string[] fields,
        Func<EventRecord, IList<object>, SecurityEvent> map,
        List<SecurityEvent> into,
        CancellationToken cancellationToken)
    {
        var query = filePath is null
            ? new EventLogQuery(SecurityLogName, PathType.LogName, xpath)
            : new EventLogQuery(filePath, PathType.FilePath, xpath);

        // Newest first: when the limit is reached, the recent events are the ones kept.
        query.ReverseDirection = true;

        // Named fields are read directly (no XML parsing); a missing field comes back as null.
        using var selector = new EventLogPropertySelector(
            fields.Select(name => $"Event/EventData/Data[@Name='{name}']").ToArray());
        using var reader = new EventLogReader(query);

        for (var count = 0; ; count++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var record = reader.ReadEvent();
            if (record is null)
            {
                return false;
            }

            if (count == MaxEventsPerQuery)
            {
                return true;
            }

            // ReadEvent returns EventLogRecord; the field selector is only available there.
            var values = record is EventLogRecord logRecord ? logRecord.GetPropertyValues(selector) : new object[fields.Length];
            into.Add(map(record, values));
        }
    }

    private static SecurityEvent ToLogon(SecurityEventKind kind, EventRecord record, IList<object> v) => new(
        kind,
        record.Id,
        record.TimeCreated ?? DateTime.MinValue,
        Account: Text(v[0]),
        Domain: Text(v[1]),
        AccountSid: Text(v[2]),
        IpAddress: Text(v[3]),
        Workstation: Text(v[4]),
        // SubStatus is the precise reason (e.g. wrong password); Status is the general one.
        Status: Hex(v[6]) is { } subStatus && subStatus != "0x00000000" ? subStatus : Hex(v[5]));

    private static SecurityEvent ToPrivilegeUse(EventRecord record, IList<object> v) => new(
        SecurityEventKind.SpecialPrivileges,
        record.Id,
        record.TimeCreated ?? DateTime.MinValue,
        Account: Text(v[0]),
        Domain: Text(v[1]),
        AccountSid: Text(v[2]));

    private static SecurityEvent ToAccountChange(EventRecord record, IList<object> v) => new(
        SecurityEventKind.AccountChange,
        record.Id,
        record.TimeCreated ?? DateTime.MinValue,
        Account: Text(v[0]),
        Domain: Text(v[1]),
        Member: Text(v[2]) is { } name && name != "-" ? name : Text(v[3]),
        ChangedBy: Text(v[4]));

    private static string? Text(object? value) => value switch
    {
        null => null,
        string s => s.Length == 0 ? null : s,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)
    };

    // NTSTATUS codes are documented in hex (0xC000006A: wrong password).
    private static string? Hex(object? value) => value switch
    {
        uint u => "0x" + u.ToString("X8", CultureInfo.InvariantCulture),
        int i => "0x" + i.ToString("X8", CultureInfo.InvariantCulture),
        _ => Text(value)
    };

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Read {Count} security events from {Source} (limit reached: {LimitReached})")]
    private static partial void LogRead(ILogger logger, int count, string source, bool limitReached);
}
