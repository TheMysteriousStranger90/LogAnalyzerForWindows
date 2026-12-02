using LogAnalyzerForWindows.Database;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LogAnalyzerForWindows.Tests.Database;

public sealed class DatabaseInitializerTests
{
    // Schema created by EnsureCreated in versions before migrations (December 2025): same columns as the
    // Initial migration (before RecordId/LogName), but only single-column indexes.
    private const string LegacySchemaSql = """
        CREATE TABLE "LogEntries" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_LogEntries" PRIMARY KEY AUTOINCREMENT,
            "Timestamp" TEXT NULL,
            "Level" TEXT NULL,
            "Message" TEXT NULL,
            "EventId" INTEGER NULL,
            "Source" TEXT NULL,
            "CreatedAt" TEXT NOT NULL,
            "SessionId" TEXT NULL
        );
        CREATE INDEX "IX_LogEntries_Timestamp" ON "LogEntries" ("Timestamp");
        CREATE INDEX "IX_LogEntries_Level" ON "LogEntries" ("Level");
        CREATE INDEX "IX_LogEntries_EventId" ON "LogEntries" ("EventId");
        CREATE INDEX "IX_LogEntries_Source" ON "LogEntries" ("Source");
        CREATE INDEX "IX_LogEntries_SessionId" ON "LogEntries" ("SessionId");
        INSERT INTO "LogEntries" ("Timestamp", "Level", "Message", "EventId", "Source", "CreatedAt", "SessionId")
        VALUES ('2025-12-20 10:00:00', 'Error', 'Kept after the upgrade', 7000, 'Service Control Manager',
                '2025-12-20 10:00:01', 'Session_Legacy');
        """;

    [Fact]
    public async Task InitializeAsync_NewOrExistingDatabase_ReportsWhetherItWasCreated()
    {
        // Arrange
        using var fresh = TempSqliteDatabase.CreateEmpty();
        using var legacy = TempSqliteDatabase.CreateEmpty();
        await legacy.ExecuteAsync(LegacySchemaSql);

        // Act
        var freshIsNew = await fresh.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);
        var freshAgainIsNew = await fresh.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);
        var legacyIsNew = await legacy.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(freshIsNew);
        Assert.False(freshAgainIsNew);
        Assert.False(legacyIsNew);
    }

    [Fact]
    public async Task InitializeAsync_EmptyFile_AppliesAllMigrations()
    {
        // Arrange
        using var database = TempSqliteDatabase.CreateEmpty();

        // Act
        await database.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        await using var context = await database.Factory.CreateDbContextAsync(TestContext.Current.CancellationToken);
        var pending = await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);
        Assert.Empty(pending);
        Assert.Equal(0, await context.LogEntries.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InitializeAsync_DatabaseCreatedBeforeMigrations_KeepsEntriesAndAppliesLaterMigrations()
    {
        // Arrange
        using var database = TempSqliteDatabase.CreateEmpty();
        await database.ExecuteAsync(LegacySchemaSql);

        // Act
        await database.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        var history = await database.QueryStringsAsync("""SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY 1""");
        Assert.Equal(DatabaseInitializer.LegacyBaselineMigrationId, history[0]);
        Assert.Contains(history, id => id.EndsWith("_AddLogEntryRecordIdAndLogName", StringComparison.Ordinal));

        var logs = await database.CreateRepository().GetSessionLogsAsync("Session_Legacy", TestContext.Current.CancellationToken);
        var log = Assert.Single(logs);
        Assert.Equal("Kept after the upgrade", log.Message);
        Assert.Null(log.RecordId);
    }

    [Fact]
    public async Task InitializeAsync_DatabaseCreatedBeforeMigrations_AddsMissingIndexes()
    {
        // Arrange
        using var database = TempSqliteDatabase.CreateEmpty();
        await database.ExecuteAsync(LegacySchemaSql);

        // Act
        await database.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        var indexes = await database.QueryStringsAsync(
            """SELECT name FROM sqlite_master WHERE type = 'index' AND name LIKE 'IX_LogEntries_%'""");
        Assert.Contains("IX_LogEntries_SessionId_Timestamp", indexes);
        Assert.Contains("IX_LogEntries_Level_Timestamp", indexes);
        Assert.Contains("IX_LogEntries_CreatedAt", indexes);
        Assert.Contains("IX_LogEntries_Fingerprint", indexes);
        Assert.Equal(12, indexes.Count); // 10 from the first migrations + 2 fingerprint indexes
    }

    [Fact]
    public async Task InitializeAsync_CalledTwice_LeavesDataUnchanged()
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        await database.CreateRepository().SaveLogsAsync(TestLogs.Entries(3), "Session_A", TestContext.Current.CancellationToken);

        // Act
        await database.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);

        // Assert
        var logs = await database.CreateRepository().GetSessionLogsAsync("Session_A", TestContext.Current.CancellationToken);
        Assert.Equal(3, logs.Count);
    }
}
