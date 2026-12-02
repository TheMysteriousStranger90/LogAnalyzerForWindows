using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Database.Repositories;

internal interface ILogRepository
{
    /// <summary>
    /// Stores entries with their details and records when each kind of event was first seen.
    /// </summary>
    /// <returns>The number of entries stored.</returns>
    Task<int> SaveLogsAsync(IEnumerable<LogEntry> logs, string sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores entries read from a file (possibly from another computer): like <see cref="SaveLogsAsync"/>, but they do
    /// not count as seen on this computer, so they never make a kind of event "not new" here.
    /// </summary>
    Task<int> SaveImportedLogsAsync(IEnumerable<LogEntry> logs, string sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of entries, newest first.
    /// </summary>
    Task<(List<LogEntry> Logs, int TotalCount)> GetLogsAsync(
        int pageNumber,
        int pageSize,
        LogFilter? filter = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The kinds of events among the filtered entries with their counts, the most recent first;
    /// at most <paramref name="maxCount"/>.
    /// </summary>
    /// <returns>The groups, and the number of groups without the limit.</returns>
    Task<(List<EventGroup> Groups, int TotalGroups)> GetEventGroupsAsync(
        LogFilter filter,
        int maxCount,
        CancellationToken cancellationToken = default);

    /// <summary>Marks a kind of event as known or muted; <see langword="null"/> removes the mark.</summary>
    Task SetEventTypeMarkAsync(string fingerprint, EventTypeMark? mark, CancellationToken cancellationToken = default);

    Task<Dictionary<string, EventTypeMark>> GetEventTypeMarksAsync(CancellationToken cancellationToken = default);

    /// <summary>Every kind of event recorded so far from this computer's logs.</summary>
    Task<HashSet<string>> GetRecordedFingerprintsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// One stored entry with its XML (null for entries stored by older versions); null when it no longer exists.
    /// </summary>
    Task<LogEntry?> GetEntryAsync(int id, CancellationToken cancellationToken = default);

    Task<List<string>> GetSessionIdsAsync();

    /// <summary>
    /// All entries of a session, oldest first (for export).
    /// </summary>
    Task<List<LogEntry>> GetSessionLogsAsync(string sessionId, CancellationToken cancellationToken = default);

    Task<List<string>> GetDistinctSourcesAsync(string? sessionId = null);
    Task<List<int>> GetDistinctEventIdsAsync(string? sessionId = null, int maxCount = 100);
    Task<int> ClearAllLogsAsync();
    Task<Dictionary<string, int>> GetLogStatisticsAsync(string? sessionId = null);

    Task<LogStatistics> GetDetailedStatisticsAsync(
        string? sessionId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        CancellationToken cancellationToken = default);

    Task<List<TimeSeriesPoint>> GetLogsTimeSeriesAsync(
        string? sessionId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        TimeSpan? groupBy = null,
        CancellationToken cancellationToken = default);


    Task<List<(string Source, int Count)>> GetTopSourcesAsync(
        int top = 10,
        string? sessionId = null,
        CancellationToken cancellationToken = default);

    Task<List<(int EventId, int Count)>> GetTopEventIdsAsync(
        int top = 10,
        string? sessionId = null,
        CancellationToken cancellationToken = default);

    Task<int> DeleteSessionAsync(string sessionId);
}
