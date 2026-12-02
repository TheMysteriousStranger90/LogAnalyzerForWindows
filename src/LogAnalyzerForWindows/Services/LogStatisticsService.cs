using System.Globalization;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using Microsoft.Extensions.Caching.Hybrid;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Statistics for the dashboard, cached with <see cref="HybridCache"/> (one database query per key
/// even when several callers ask at once).
/// </summary>
/// <remarks>
/// Every entry is tagged with its scope (a session or all sessions), so new entries of one session
/// invalidate only that session, the all-sessions totals and the session list.
/// </remarks>
internal sealed class LogStatisticsService(ILogRepository repository, HybridCache cache) : ILogStatisticsService
{
    private const string AllScope = "all";
    private const string StatisticsTag = "statistics";
    private const string SessionsTag = "sessions";

    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(1),
        LocalCacheExpiration = TimeSpan.FromMinutes(1)
    };

    public Task<LogStatistics> GetStatisticsAsync(string? sessionId, CancellationToken ct = default) =>
        GetOrCreateAsync(
            $"stats:{Scope(sessionId)}",
            sessionId,
            token => new ValueTask<LogStatistics>(repository.GetDetailedStatisticsAsync(sessionId, cancellationToken: token)),
            ct);

    public Task<List<TimeSeriesPoint>> GetTimeSeriesAsync(string? sessionId, TimeSpan? groupBy, CancellationToken ct = default)
    {
        var minutes = (groupBy?.TotalMinutes ?? 60).ToString(CultureInfo.InvariantCulture);

        return GetOrCreateAsync(
            $"timeseries:{Scope(sessionId)}:{minutes}",
            sessionId,
            token => new ValueTask<List<TimeSeriesPoint>>(
                repository.GetLogsTimeSeriesAsync(sessionId, groupBy: groupBy, cancellationToken: token)),
            ct);
    }

    public Task<List<SourceCount>> GetTopSourcesAsync(int top, string? sessionId, CancellationToken ct = default) =>
        GetOrCreateAsync(
            $"sources:{Scope(sessionId)}:{top}",
            sessionId,
            async token => (await repository.GetTopSourcesAsync(top, sessionId, token))
                .Select(x => new SourceCount(x.Source, x.Count))
                .ToList(),
            ct);

    public Task<List<EventIdCount>> GetTopEventIdsAsync(int top, string? sessionId, CancellationToken ct = default) =>
        GetOrCreateAsync(
            $"eventids:{Scope(sessionId)}:{top}",
            sessionId,
            async token => (await repository.GetTopEventIdsAsync(top, sessionId, token))
                .Select(x => new EventIdCount(x.EventId, x.Count))
                .ToList(),
            ct);

    public async Task<List<string>> GetSessionsAsync(CancellationToken ct = default) =>
        await cache.GetOrCreateAsync(
            "sessions",
            async _ => await repository.GetSessionIdsAsync(),
            EntryOptions,
            [StatisticsTag, SessionsTag],
            ct);

    public async Task InvalidateCacheAsync(string? sessionId = null, CancellationToken ct = default)
    {
        if (sessionId is null)
        {
            await cache.RemoveByTagAsync(StatisticsTag, ct);
            return;
        }

        await cache.RemoveByTagAsync([ScopeTag(sessionId), ScopeTag(null), SessionsTag], ct);
    }

    private async Task<T> GetOrCreateAsync<T>(
        string key,
        string? sessionId,
        Func<CancellationToken, ValueTask<T>> factory,
        CancellationToken ct) =>
        await cache.GetOrCreateAsync(key, factory, EntryOptions, [StatisticsTag, ScopeTag(sessionId)], ct);

    private static string Scope(string? sessionId) => sessionId ?? AllScope;

    private static string ScopeTag(string? sessionId) => $"scope:{Scope(sessionId)}";
}
