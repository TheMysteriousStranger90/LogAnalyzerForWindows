using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

/// <summary>
/// Dashboard statistics, cached for a short time. A <see langword="null"/> session id means all sessions.
/// </summary>
internal interface ILogStatisticsService
{
    Task<LogStatistics> GetStatisticsAsync(string? sessionId, CancellationToken ct = default);
    Task<List<TimeSeriesPoint>> GetTimeSeriesAsync(string? sessionId, TimeSpan? groupBy, CancellationToken ct = default);
    Task<List<SourceCount>> GetTopSourcesAsync(int top, string? sessionId, CancellationToken ct = default);
    Task<List<EventIdCount>> GetTopEventIdsAsync(int top, string? sessionId, CancellationToken ct = default);
    Task<List<string>> GetSessionsAsync(CancellationToken ct = default);

    /// <summary>
    /// Drops cached statistics after the stored data changed: of one session (and the all-sessions totals),
    /// or everything when <paramref name="sessionId"/> is <see langword="null"/>.
    /// </summary>
    Task InvalidateCacheAsync(string? sessionId = null, CancellationToken ct = default);
}
