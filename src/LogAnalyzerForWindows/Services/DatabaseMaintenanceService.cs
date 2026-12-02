using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using LogAnalyzerForWindows.Database;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Services;

/// <inheritdoc cref="IDatabaseMaintenanceService"/>
internal sealed partial class DatabaseMaintenanceService(
    IDbContextFactory<LogAnalyzerDbContext> contextFactory,
    ILogStatisticsService statisticsService,
    TimeProvider timeProvider,
    ILogger<DatabaseMaintenanceService> logger) : IDatabaseMaintenanceService, IDisposable
{
    /// <summary>After deletions by age, compaction runs at most this often.</summary>
    internal static readonly TimeSpan CompactionInterval = TimeSpan.FromDays(1);

    private const long BytesPerMegabyte = 1024L * 1024L;

    // Over the limit, the oldest entries are deleted until the database is at this share of it,
    // so it does not hit the limit again with the next batch.
    private const double SizeTargetRatio = 0.9;

    private const int MaxSizeRounds = 5;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset? _lastCompactedAt;

    public async Task<RetentionResult> ApplyRetentionAsync(
        RetentionSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                var deletedByAge = await DeleteOlderThanAsync(context, settings.KeepDays, cancellationToken)
                    .ConfigureAwait(false);
                var deletedBySize = await DeleteOverSizeLimitAsync(context, settings.MaxDatabaseSizeMb, cancellationToken)
                    .ConfigureAwait(false);

                var compacted = false;
                if (deletedByAge + deletedBySize > 0)
                {
                    await statisticsService.InvalidateCacheAsync(ct: cancellationToken).ConfigureAwait(false);

                    // Over the size limit the file must shrink now (the deletion alone only frees pages inside it);
                    // after deletions by age once a day is enough.
                    var now = timeProvider.GetUtcNow();
                    if (deletedBySize > 0 || _lastCompactedAt is not { } last || now - last >= CompactionInterval)
                    {
                        compacted = await CompactCoreAsync(context, cancellationToken).ConfigureAwait(false);
                    }
                }

                var size = await GetFileSizeAsync(context, cancellationToken).ConfigureAwait(false);
                return new RetentionResult(deletedByAge, deletedBySize, compacted, size);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> CompactAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using (context.ConfigureAwait(false))
            {
                return await CompactCoreAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<long> GetDatabaseSizeAsync(CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            return await GetFileSizeAsync(context, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<int> DeleteOlderThanAsync(LogAnalyzerDbContext context, int keepDays, CancellationToken cancellationToken)
    {
        if (keepDays <= 0)
        {
            return 0;
        }

        // Event times are local; entries without one are judged by when they were stored (UTC).
        var cutoff = timeProvider.GetLocalNow().DateTime.AddDays(-keepDays);
        var storedCutoff = timeProvider.GetUtcNow().UtcDateTime.AddDays(-keepDays);

        var deleted = await context.LogEntries
            .Where(e => e.Timestamp < cutoff || (e.Timestamp == null && e.CreatedAt < storedCutoff))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        if (deleted > 0)
        {
            LogDeletedByAge(logger, deleted, keepDays);
            await OptimizeFullTextIndexAsync(context, cancellationToken).ConfigureAwait(false);
        }

        return deleted;
    }

    private async Task<int> DeleteOverSizeLimitAsync(LogAnalyzerDbContext context, int maxSizeMb, CancellationToken cancellationToken)
    {
        if (maxSizeMb <= 0)
        {
            return 0;
        }

        var limit = maxSizeMb * BytesPerMegabyte;
        var target = (long)(limit * SizeTargetRatio);
        var used = await GetUsedBytesAsync(context, cancellationToken).ConfigureAwait(false);
        if (used <= limit)
        {
            return 0;
        }

        var deleted = 0;
        for (var round = 0; round < MaxSizeRounds && used > target; round++)
        {
            var count = await context.LogEntries.CountAsync(cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            // Assume entries of similar size: keep the share of them that fits the target.
            var keep = (int)(count * ((double)target / used));
            var toDelete = Math.Max(1, count - keep);

            deleted += await context.LogEntries
                .OrderBy(e => e.Timestamp)
                .ThenBy(e => e.Id)
                .Take(toDelete)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            // FTS5 first records deletions in the index; merging reclaims their space, so the size can be measured.
            await OptimizeFullTextIndexAsync(context, cancellationToken).ConfigureAwait(false);
            used = await GetUsedBytesAsync(context, cancellationToken).ConfigureAwait(false);
        }

        LogDeletedBySize(logger, deleted, maxSizeMb);
        return deleted;
    }

    private async Task<bool> CompactCoreAsync(LogAnalyzerDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            await context.Database.ExecuteSqlRawAsync("VACUUM", cancellationToken).ConfigureAwait(false);
            _lastCompactedAt = timeProvider.GetUtcNow();
            LogCompacted(logger);
            return true;
        }
        catch (SqliteException ex)
        {
            // Busy (for example, monitoring is writing): the next run tries again.
            LogCompactionFailed(logger, ex);
            return false;
        }
    }

    private static Task<int> OptimizeFullTextIndexAsync(LogAnalyzerDbContext context, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(
            """INSERT INTO "LogEntriesFts"("LogEntriesFts") VALUES ('optimize');""",
            cancellationToken);

    // Pages in use; deleted rows free pages at once, but the file only shrinks with VACUUM.
    private static Task<long> GetUsedBytesAsync(LogAnalyzerDbContext context, CancellationToken cancellationToken) =>
        context.Database
            .SqlQuery<long>(
                $"""SELECT (p.page_count - f.freelist_count) * s.page_size AS "Value" FROM pragma_page_count() AS p, pragma_freelist_count() AS f, pragma_page_size() AS s""")
            .SingleAsync(cancellationToken);

    private static Task<long> GetFileSizeAsync(LogAnalyzerDbContext context, CancellationToken cancellationToken) =>
        context.Database
            .SqlQuery<long>(
                $"""SELECT p.page_count * s.page_size AS "Value" FROM pragma_page_count() AS p, pragma_page_size() AS s""")
            .SingleAsync(cancellationToken);

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention: deleted {Count} entries older than {Days} days")]
    private static partial void LogDeletedByAge(ILogger logger, int count, int days);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention: deleted the {Count} oldest entries to stay under {LimitMb} MB")]
    private static partial void LogDeletedBySize(ILogger logger, int count, int limitMb);

    [LoggerMessage(Level = LogLevel.Information, Message = "Database compacted")]
    private static partial void LogCompacted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Compacting the database failed; it is tried again later")]
    private static partial void LogCompactionFailed(ILogger logger, Exception exception);
}
