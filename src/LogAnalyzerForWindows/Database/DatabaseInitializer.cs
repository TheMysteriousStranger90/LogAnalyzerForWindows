using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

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

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (context.ConfigureAwait(false))
        {
            await BaselineLegacyDatabaseAsync(context, cancellationToken).ConfigureAwait(false);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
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
}
