using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Database;

internal sealed partial class DatabaseInitializer(
    IDbContextFactory<LogAnalyzerDbContext> contextFactory,
    ILogger<DatabaseInitializer> logger) : IDatabaseInitializer
{
    /// <summary>
    /// The migration whose schema matches databases created by <c>EnsureCreated</c> in versions before migrations were used.
    /// </summary>
    internal const string LegacyBaselineMigrationId = "20260203190033_Initial";

    private const string LogEntriesTable = "LogEntries";
    private const int BackfillBatchSize = 1000;

    /// <summary>
    /// Indexes created by the Initial migration. Databases created by <c>EnsureCreated</c> before 2026-02-03
    /// have the same columns but only some of these indexes, so the missing ones are added during baselining.
    /// </summary>
    private static readonly string[] LegacyBaselineIndexes =
    [
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_CreatedAt" ON "LogEntries" ("CreatedAt");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_EventId" ON "LogEntries" ("EventId");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_Level" ON "LogEntries" ("Level");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_Level_Timestamp" ON "LogEntries" ("Level", "Timestamp");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_SessionId" ON "LogEntries" ("SessionId");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_SessionId_Level" ON "LogEntries" ("SessionId", "Level");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_SessionId_Source" ON "LogEntries" ("SessionId", "Source");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_SessionId_Timestamp" ON "LogEntries" ("SessionId", "Timestamp");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_Source" ON "LogEntries" ("Source");""",
        """CREATE INDEX IF NOT EXISTS "IX_LogEntries_Timestamp" ON "LogEntries" ("Timestamp");"""
    ];

    public async Task<bool> InitializeAsync(CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            var isNew = !await TableExistsAsync(context, LogEntriesTable, cancellationToken).ConfigureAwait(false);

            await BaselineLegacyDatabaseAsync(context, cancellationToken).ConfigureAwait(false);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            await BackfillFingerprintsAsync(context, cancellationToken).ConfigureAwait(false);

            return isNew;
        }
    }

    /// <summary>
    /// Computes fingerprints for entries stored before fingerprints existed, and records when each kind of event
    /// was first seen. Runs once in practice: afterwards every stored entry has a fingerprint.
    /// </summary>
    private async Task BackfillFingerprintsAsync(LogAnalyzerDbContext context, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            var batch = await context.LogEntries
                .AsTracking()
                .Where(e => e.Fingerprint == null)
                .OrderBy(e => e.Id)
                .Take(BackfillBatchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (batch.Count == 0)
            {
                break;
            }

            foreach (var entry in batch)
            {
                entry.Fingerprint = EventFingerprint.Compute(entry.LogName, entry.Source, entry.EventId, entry.Message);
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            context.ChangeTracker.Clear();
            total += batch.Count;
        }

        if (total == 0)
        {
            return;
        }

        // Entries stored by older versions were all read on this computer.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "SeenEventTypes" ("Fingerprint", "FirstSeen", "LastSeen", "FirstRecordedAt")
            SELECT "Fingerprint", MIN("Timestamp"), MAX("Timestamp"), MIN("CreatedAt")
            FROM "LogEntries"
            WHERE "Fingerprint" IS NOT NULL AND "Timestamp" IS NOT NULL
            GROUP BY "Fingerprint"
            ON CONFLICT ("Fingerprint") DO UPDATE SET
                "FirstSeen" = min("FirstSeen", excluded."FirstSeen"),
                "LastSeen" = max("LastSeen", excluded."LastSeen")
            """,
            cancellationToken).ConfigureAwait(false);

        LogFingerprintsBackfilled(logger, total);
    }

    private async Task BaselineLegacyDatabaseAsync(LogAnalyzerDbContext context, CancellationToken cancellationToken)
    {
        var historyRepository = context.GetService<IHistoryRepository>();

        if (await historyRepository.ExistsAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (!await TableExistsAsync(context, LogEntriesTable, cancellationToken).ConfigureAwait(false))
        {
            // A new, empty database: MigrateAsync creates the whole schema.
            return;
        }

        LogBaseliningLegacyDatabase(logger, LegacyBaselineMigrationId);

        var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            foreach (var createIndexSql in LegacyBaselineIndexes)
            {
                await context.Database.ExecuteSqlRawAsync(createIndexSql, cancellationToken).ConfigureAwait(false);
            }

            await context.Database
                .ExecuteSqlRawAsync(historyRepository.GetCreateIfNotExistsScript(), cancellationToken)
                .ConfigureAwait(false);

            var baselineRow = new HistoryRow(LegacyBaselineMigrationId, ProductInfo.GetVersion());
            await context.Database
                .ExecuteSqlRawAsync(historyRepository.GetInsertScript(baselineRow), cancellationToken)
                .ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<bool> TableExistsAsync(
        LogAnalyzerDbContext context,
        string tableName,
        CancellationToken cancellationToken)
    {
        var count = await context.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = {tableName}")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        return count > 0;
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Database without migrations history found; baselining it to migration {MigrationId}")]
    private static partial void LogBaseliningLegacyDatabase(ILogger logger, string migrationId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Computed fingerprints for {Count} stored entries")]
    private static partial void LogFingerprintsBackfilled(ILogger logger, int count);
}
