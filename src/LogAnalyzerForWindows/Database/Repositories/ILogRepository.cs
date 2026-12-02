using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Database.Repositories;

internal interface ILogRepository
{
    /// <summary>
    /// Stores entries with their details and records when each kind of event was first seen.
    /// </summary>
    /// <returns>The number of entries stored.</returns>
    Task<int> SaveLogsAsync(IEnumerable<LogEntry> logs, string sessionId, CancellationToken cancellationToken = default);

    Task<(List<LogEntry> Logs, int TotalCount)> GetLogsAsync(
        int pageNumber,
        int pageSize,
        string? levelFilter = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        string? sessionId = null,
        string? searchText = null,
        int? eventIdFilter = null,
        string? sourceFilter = null);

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
