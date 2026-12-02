using LogAnalyzerForWindows.Models;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace LogAnalyzerForWindows.Database.Repositories;

internal sealed class LogRepository(IDbContextFactory<LogAnalyzerDbContext> contextFactory, TimeProvider timeProvider)
    : ILogRepository
{
    /// <summary>For all sessions, a kind of event first recorded within this period is new.</summary>
    internal static readonly TimeSpan NewEventTypeWindow = TimeSpan.FromHours(24);

    public Task<int> SaveLogsAsync(
        IEnumerable<LogEntry> logs,
        string sessionId,
        CancellationToken cancellationToken = default) =>
        SaveCoreAsync(logs, sessionId, recordSeenEventTypes: true, cancellationToken);

    public Task<int> SaveImportedLogsAsync(
        IEnumerable<LogEntry> logs,
        string sessionId,
        CancellationToken cancellationToken = default) =>
        SaveCoreAsync(logs, sessionId, recordSeenEventTypes: false, cancellationToken);

    private async Task<int> SaveCoreAsync(
        IEnumerable<LogEntry> logs,
        string sessionId,
        bool recordSeenEventTypes,
        CancellationToken cancellationToken)
    {
        var createdAt = timeProvider.GetUtcNow().UtcDateTime;
        var entities = logs.Select(log => new LogEntryEntity
        {
            RecordId = log.RecordId,
            LogName = log.LogName,
            Timestamp = log.Timestamp,
            Level = log.Level,
            Message = log.Message,
            EventId = log.EventId,
            Source = log.Source,
            Computer = log.Computer,
            Fingerprint = log.Fingerprint ?? EventFingerprint.Compute(log.LogName, log.Source, log.EventId, log.Message),
            EventDataJson = log.EventDataJson,
            Details = log.Xml is null ? null : new LogEntryDetails { Xml = log.Xml },
            CreatedAt = createdAt,
            SessionId = sessionId
        }).ToList();

        if (entities.Count == 0)
        {
            return 0;
        }

        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            // One transaction: the entries, their details and the first-seen records are stored together.
            var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                context.LogEntries.AddRange(entities);
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                if (recordSeenEventTypes)
                {
                    await RecordSeenEventTypesAsync(context, entities, cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        return entities.Count;
    }

    /// <summary>
    /// Extends the first/last-seen range of each kind of event in <paramref name="entities"/>.
    /// </summary>
    private async Task RecordSeenEventTypesAsync(
        LogAnalyzerDbContext context,
        List<LogEntryEntity> entities,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetLocalNow().DateTime;
        var recordedAt = entities[0].CreatedAt;
        var seenTypes = entities
            .GroupBy(e => e.Fingerprint!, StringComparer.Ordinal)
            .Select(g => (
                Fingerprint: g.Key,
                FirstSeen: g.Min(e => e.Timestamp ?? now),
                LastSeen: g.Max(e => e.Timestamp ?? now)));

        foreach (var (fingerprint, firstSeen, lastSeen) in seenTypes)
        {
            // Parameterized; dates are bound in the same text format EF Core stores them in, so min/max compare correctly.
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "SeenEventTypes" ("Fingerprint", "FirstSeen", "LastSeen", "FirstRecordedAt")
                 VALUES ({fingerprint}, {firstSeen}, {lastSeen}, {recordedAt})
                 ON CONFLICT ("Fingerprint") DO UPDATE SET
                     "FirstSeen" = min("FirstSeen", excluded."FirstSeen"),
                     "LastSeen" = max("LastSeen", excluded."LastSeen")
                 """,
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<(List<LogEntry> Logs, int TotalCount)> GetLogsAsync(
        int pageNumber,
        int pageSize,
        LogFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var query = ApplyFilters(context, context.LogEntries.AsNoTracking(), filter ?? LogFilter.None);

            var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

            var logs = await query
                .OrderByDescending(e => e.Timestamp)
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .Select(e => new LogEntry
                {
                    Id = e.Id,
                    RecordId = e.RecordId,
                    LogName = e.LogName,
                    Timestamp = e.Timestamp,
                    Level = e.Level,
                    Message = e.Message,
                    EventId = e.EventId,
                    Source = e.Source,
                    Computer = e.Computer,
                    Fingerprint = e.Fingerprint,
                    EventDataJson = e.EventDataJson
                })
                .ToListAsync(cancellationToken).ConfigureAwait(false);

            return (logs, totalCount);
        }
    }

    public async Task<(List<EventGroup> Groups, int TotalGroups)> GetEventGroupsAsync(
        LogFilter filter,
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var query = ApplyFilters(context, context.LogEntries.AsNoTracking().Where(e => e.Fingerprint != null), filter);

            var totalGroups = await query
                .Select(e => e.Fingerprint)
                .Distinct()
                .CountAsync(cancellationToken)
                .ConfigureAwait(false);

            var stats = await query
                .GroupBy(e => e.Fingerprint!)
                .Select(g => new
                {
                    Fingerprint = g.Key,
                    Count = g.Count(),
                    FirstSeen = g.Min(e => e.Timestamp),
                    LastSeen = g.Max(e => e.Timestamp),
                    LatestId = g.Max(e => e.Id)
                })
                .OrderByDescending(g => g.LastSeen)
                .ThenByDescending(g => g.LatestId)
                .Take(maxCount)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (stats.Count == 0)
            {
                return ([], totalGroups);
            }

            // The latest entry of each group supplies the level, source and message shown for the group.
            var latestIds = stats.Select(g => g.LatestId).ToList();
            var samples = await context.LogEntries
                .AsNoTracking()
                .Where(e => latestIds.Contains(e.Id))
                .Select(e => new { e.Id, e.Level, e.Source, e.EventId, e.LogName, e.Message })
                .ToDictionaryAsync(e => e.Id, cancellationToken)
                .ConfigureAwait(false);

            var fingerprints = stats.Select(g => g.Fingerprint).ToList();
            var marks = await context.EventTypeStates
                .AsNoTracking()
                .Where(s => fingerprints.Contains(s.Fingerprint))
                .ToDictionaryAsync(s => s.Fingerprint, s => s.Mark, StringComparer.Ordinal, cancellationToken)
                .ConfigureAwait(false);

            var firstRecorded = await context.SeenEventTypes
                .AsNoTracking()
                .Where(s => fingerprints.Contains(s.Fingerprint))
                .ToDictionaryAsync(s => s.Fingerprint, s => s.FirstRecordedAt, StringComparer.Ordinal, cancellationToken)
                .ConfigureAwait(false);

            var newSince = await GetNewSinceAsync(context, filter.SessionId, cancellationToken).ConfigureAwait(false);

            var groups = stats.Select(g =>
            {
                var sample = samples[g.LatestId];
                EventTypeMark? mark = marks.TryGetValue(g.Fingerprint, out var m) ? m : null;

                // A marked kind was already looked at, so it is not new. Imported entries have no first-recorded time:
                // "new" is about this computer only.
                var isNew = mark is null &&
                            firstRecorded.TryGetValue(g.Fingerprint, out var recordedAt) &&
                            recordedAt >= newSince;

                return new EventGroup(
                    g.Fingerprint, sample.Level, sample.Source, sample.EventId, sample.LogName, sample.Message,
                    g.Count, g.FirstSeen, g.LastSeen, mark, isNew, g.LatestId);
            }).ToList();

            return (groups, totalGroups);
        }
    }

    /// <summary>
    /// A kind of event is new when it was first recorded since this time (UTC): the start of the session,
    /// or <see cref="NewEventTypeWindow"/> ago for all sessions.
    /// </summary>
    private async Task<DateTime> GetNewSinceAsync(
        LogAnalyzerDbContext context,
        string? sessionId,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var sessionStart = await context.LogEntries
                .Where(e => e.SessionId == sessionId)
                .MinAsync(e => (DateTime?)e.CreatedAt, cancellationToken)
                .ConfigureAwait(false);

            if (sessionStart is { } start)
            {
                return start;
            }
        }

        return timeProvider.GetUtcNow().UtcDateTime - NewEventTypeWindow;
    }

    public async Task SetEventTypeMarkAsync(
        string fingerprint,
        EventTypeMark? mark,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);

        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            if (mark is not { } value)
            {
                await context.EventTypeStates
                    .Where(s => s.Fingerprint == fingerprint)
                    .ExecuteDeleteAsync(cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            var markText = value.ToString();
            var changedAt = timeProvider.GetUtcNow().UtcDateTime;
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "EventTypeStates" ("Fingerprint", "Mark", "ChangedAt")
                 VALUES ({fingerprint}, {markText}, {changedAt})
                 ON CONFLICT ("Fingerprint") DO UPDATE SET "Mark" = excluded."Mark", "ChangedAt" = excluded."ChangedAt"
                 """,
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<Dictionary<string, EventTypeMark>> GetEventTypeMarksAsync(CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await context.EventTypeStates
                .AsNoTracking()
                .ToDictionaryAsync(s => s.Fingerprint, s => s.Mark, StringComparer.Ordinal, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task<HashSet<string>> GetRecordedFingerprintsAsync(CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var fingerprints = await context.SeenEventTypes
                .AsNoTracking()
                .Select(s => s.Fingerprint)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return new HashSet<string>(fingerprints, StringComparer.Ordinal);
        }
    }

    public async Task<LogEntry?> GetEntryAsync(int id, CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await context.LogEntries
                .AsNoTracking()
                .Where(e => e.Id == id)
                .Select(e => new LogEntry
                {
                    Id = e.Id,
                    RecordId = e.RecordId,
                    LogName = e.LogName,
                    Timestamp = e.Timestamp,
                    Level = e.Level,
                    Message = e.Message,
                    EventId = e.EventId,
                    Source = e.Source,
                    Computer = e.Computer,
                    Fingerprint = e.Fingerprint,
                    EventDataJson = e.EventDataJson,
                    Xml = e.Details != null ? e.Details.Xml : null
                })
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task<List<string>> GetSessionIdsAsync()
    {
        var context = await contextFactory.CreateDbContextAsync().ConfigureAwait(false);
        await using (context)
        {
            return await context.LogEntries
                .AsNoTracking()
                .Where(e => e.SessionId != null)
                .Select(e => e.SessionId!)
                .Distinct()
                .OrderByDescending(s => s)
                .ToListAsync().ConfigureAwait(false);
        }
    }

    public async Task<List<LogEntry>> GetSessionLogsAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await context.LogEntries
                .AsNoTracking()
                .Where(e => e.SessionId == sessionId)
                .OrderBy(e => e.Timestamp)
                .Select(e => new LogEntry
                {
                    Id = e.Id,
                    RecordId = e.RecordId,
                    LogName = e.LogName,
                    Timestamp = e.Timestamp,
                    Level = e.Level,
                    Message = e.Message,
                    EventId = e.EventId,
                    Source = e.Source,
                    Computer = e.Computer,
                    Fingerprint = e.Fingerprint,
                    EventDataJson = e.EventDataJson
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public async Task<List<string>> GetDistinctSourcesAsync(string? sessionId = null)
    {
        var context = await contextFactory.CreateDbContextAsync().ConfigureAwait(false);
        await using (context)
        {
            var query = context.LogEntries.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                query = query.Where(e => e.SessionId == sessionId);
            }

            return await query
                .Where(e => e.Source != null)
                .Select(e => e.Source!)
                .Distinct()
                .OrderBy(s => s)
                .ToListAsync().ConfigureAwait(false);
        }
    }

    public async Task<List<int>> GetDistinctEventIdsAsync(string? sessionId = null, int maxCount = 100)
    {
        var context = await contextFactory.CreateDbContextAsync().ConfigureAwait(false);
        await using (context)
        {
            var query = context.LogEntries.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                query = query.Where(e => e.SessionId == sessionId);
            }

            return await query
                .Where(e => e.EventId != null)
                .Select(e => e.EventId!.Value)
                .Distinct()
                .OrderBy(id => id)
                .Take(maxCount)
                .ToListAsync().ConfigureAwait(false);
        }
    }

    public async Task<int> ClearAllLogsAsync()
    {
        var context = await contextFactory.CreateDbContextAsync().ConfigureAwait(false);
        await using (context)
        {
            return await context.LogEntries
                .ExecuteDeleteAsync()
                .ConfigureAwait(false);
        }
    }

    public async Task<Dictionary<string, int>> GetLogStatisticsAsync(string? sessionId = null)
    {
        var context = await contextFactory.CreateDbContextAsync().ConfigureAwait(false);
        await using (context)
        {
            var query = context.LogEntries.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                query = query.Where(e => e.SessionId == sessionId);
            }

            return await query
                .GroupBy(e => e.Level ?? "Unknown")
                .Select(g => new { Level = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Level, x => x.Count).ConfigureAwait(false);
        }
    }

    public async Task<LogStatistics> GetDetailedStatisticsAsync(
        string? sessionId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var query = context.LogEntries.AsNoTracking().AsQueryable();

            if (!string.IsNullOrEmpty(sessionId))
                query = query.Where(l => l.SessionId == sessionId);

            if (startDate.HasValue)
                query = query.Where(l => l.Timestamp >= startDate.Value);

            if (endDate.HasValue)
                query = query.Where(l => l.Timestamp <= endDate.Value);

            var levelCounts = await query
                .GroupBy(l => l.Level ?? "Unknown")
                .Select(g => new { Level = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Level, x => x.Count, cancellationToken)
                .ConfigureAwait(false);

            var totalCount = levelCounts.Values.Sum();

            return new LogStatistics
            {
                TotalLogs = totalCount,
                ErrorCount = levelCounts.GetValueOrDefault("Error", 0),
                WarningCount = levelCounts.GetValueOrDefault("Warning", 0),
                InformationCount = levelCounts.GetValueOrDefault("Information", 0),
                AuditSuccessCount = levelCounts.GetValueOrDefault("AuditSuccess", 0),
                AuditFailureCount = levelCounts.GetValueOrDefault("AuditFailure", 0),
                OtherCount = levelCounts.GetValueOrDefault("Other", 0) + levelCounts.GetValueOrDefault("Unknown", 0)
            };
        }
    }

    public async Task<List<TimeSeriesPoint>> GetLogsTimeSeriesAsync(
        string? sessionId = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        TimeSpan? groupBy = null,
        CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var query = context.LogEntries.AsNoTracking().AsQueryable();

            if (!string.IsNullOrEmpty(sessionId))
                query = query.Where(l => l.SessionId == sessionId);

            if (startDate.HasValue)
                query = query.Where(l => l.Timestamp >= startDate.Value);

            if (endDate.HasValue)
                query = query.Where(l => l.Timestamp <= endDate.Value);

            var interval = groupBy ?? TimeSpan.FromHours(1);

            List<TimeSeriesPoint> result;

            if (interval.TotalHours >= 24)
            {
                var grouped = await query
                    .Where(l => l.Timestamp.HasValue)
                    .GroupBy(l => new { l.Timestamp!.Value.Year, l.Timestamp.Value.Month, l.Timestamp.Value.Day })
                    .Select(g => new { Date = g.Key, Count = g.Count() })
                    .OrderBy(x => x.Date.Year).ThenBy(x => x.Date.Month).ThenBy(x => x.Date.Day)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                result = grouped.Select(g => new TimeSeriesPoint
                {
                    Time = new DateTime(g.Date.Year, g.Date.Month, g.Date.Day),
                    Count = g.Count
                }).ToList();
            }
            else
            {
                var grouped = await query
                    .Where(l => l.Timestamp.HasValue)
                    .GroupBy(l => new
                    {
                        l.Timestamp!.Value.Year,
                        l.Timestamp.Value.Month,
                        l.Timestamp.Value.Day,
                        l.Timestamp.Value.Hour
                    })
                    .Select(g => new { Date = g.Key, Count = g.Count() })
                    .OrderBy(x => x.Date.Year).ThenBy(x => x.Date.Month).ThenBy(x => x.Date.Day)
                    .ThenBy(x => x.Date.Hour)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                result = grouped.Select(g => new TimeSeriesPoint
                {
                    Time = new DateTime(g.Date.Year, g.Date.Month, g.Date.Day, g.Date.Hour, 0, 0),
                    Count = g.Count
                }).ToList();
            }

            return result;
        }
    }

    public async Task<List<(string Source, int Count)>> GetTopSourcesAsync(
        int top = 10,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var query = context.LogEntries.AsNoTracking().AsQueryable();

            if (!string.IsNullOrEmpty(sessionId))
                query = query.Where(l => l.SessionId == sessionId);

            var result = await query
                .Where(l => l.Source != null)
                .GroupBy(l => l.Source!)
                .Select(g => new { Source = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .Take(top)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return result.Select(x => (x.Source, x.Count)).ToList();
        }
    }

    public async Task<List<(int EventId, int Count)>> GetTopEventIdsAsync(
        int top = 10,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var query = context.LogEntries.AsNoTracking().AsQueryable();

            if (!string.IsNullOrEmpty(sessionId))
                query = query.Where(l => l.SessionId == sessionId);

            var result = await query
                .Where(l => l.EventId.HasValue)
                .GroupBy(l => l.EventId!.Value)
                .Select(g => new { EventId = g.Key, Count = g.Count() })
                .OrderByDescending(x => x.Count)
                .Take(top)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return result.Select(x => (x.EventId, x.Count)).ToList();
        }
    }

    private static IQueryable<LogEntryEntity> ApplyFilters(
        LogAnalyzerDbContext context,
        IQueryable<LogEntryEntity> query,
        LogFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.Level))
            query = query.Where(e => e.Level == filter.Level);

        if (filter.StartDate.HasValue)
            query = query.Where(e => e.Timestamp >= filter.StartDate.Value);

        if (filter.EndDate.HasValue)
            query = query.Where(e => e.Timestamp <= filter.EndDate.Value);

        if (!string.IsNullOrWhiteSpace(filter.SessionId))
            query = query.Where(e => e.SessionId == filter.SessionId);

        if (FullTextQuery.Build(filter.SearchText) is { } match)
        {
            // The full-text index (LogEntriesFts) answers the search; its rowid is LogEntries.Id.
            var matchingIds = context.Database.SqlQuery<int>(
                $"""SELECT rowid AS "Value" FROM "LogEntriesFts" WHERE "LogEntriesFts" MATCH {match}""");
            query = query.Where(e => matchingIds.Contains(e.Id));
        }

        if (!string.IsNullOrWhiteSpace(filter.FieldName) && !string.IsNullOrWhiteSpace(filter.FieldValue))
        {
            // A quoted JSON path, so field names with spaces or dots work; path and value are parameters.
            var path = "$.\"" + filter.FieldName.Trim().Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
            var value = filter.FieldValue.Trim();
            var fieldIds = context.Database.SqlQuery<int>(
                $"""
                 SELECT "Id" AS "Value" FROM "LogEntries"
                 WHERE "EventDataJson" IS NOT NULL AND json_extract("EventDataJson", {path}) = {value} COLLATE NOCASE
                 """);
            query = query.Where(e => fieldIds.Contains(e.Id));
        }

        if (filter.EventId.HasValue)
            query = query.Where(e => e.EventId == filter.EventId.Value);

        if (!string.IsNullOrWhiteSpace(filter.Source))
            query = query.Where(e => e.Source == filter.Source);

        if (!string.IsNullOrWhiteSpace(filter.Fingerprint))
            query = query.Where(e => e.Fingerprint == filter.Fingerprint);

        if (!filter.IncludeMuted)
        {
            query = query.Where(e => !context.EventTypeStates.Any(
                s => s.Fingerprint == e.Fingerprint && s.Mark == EventTypeMark.Muted));
        }

        return query;
    }

    public async Task<int> DeleteSessionAsync(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return 0;

        var context = await contextFactory.CreateDbContextAsync().ConfigureAwait(false);
        await using (context)
        {
            return await context.LogEntries
                .Where(e => e.SessionId == sessionId)
                .ExecuteDeleteAsync()
                .ConfigureAwait(false);
        }
    }
}
