using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LogAnalyzerForWindows.Tests.Database;

/// <summary>
/// Event details, fingerprints, first-seen records and the full-text index (migration AddEventDetailsAndSearch).
/// </summary>
public sealed class EventStorageTests : IAsyncLifetime
{
    private const string Xml = """<Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System /></Event>""";

    private TempSqliteDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _database = await TempSqliteDatabase.CreateMigratedAsync();

    private static LogEntry DetailedEntry(long recordId, string message, string? eventDataJson = null) =>
        TestLogs.Entry(recordId, message: message) with
        {
            Computer = "PC-01",
            Xml = Xml,
            EventDataJson = eventDataJson
        };

    [Fact]
    public async Task SaveLogsAsync_EntryWithXml_StoresDetailsFieldsAndFingerprint()
    {
        // Arrange
        var repository = _database.CreateRepository();
        var entry = DetailedEntry(1, "Disk error", """{"DeviceName":"\\Device\\Harddisk0"}""");

        // Act
        await repository.SaveLogsAsync([entry], "Session_A", Ct);

        // Assert
        var (logs, _) = await repository.GetLogsAsync(1, 10, cancellationToken: Ct);
        var stored = Assert.Single(logs);
        Assert.Equal("PC-01", stored.Computer);
        Assert.Equal(EventFingerprint.Compute("System", "TestSource", 1000, "Disk error"), stored.Fingerprint);
        Assert.Equal(@"\Device\Harddisk0", stored.EventData!["DeviceName"]);

        await using var context = await _database.Factory.CreateDbContextAsync(Ct);
        var details = await context.LogEntryDetails.SingleAsync(Ct);
        Assert.Equal(stored.Id, details.EntryId);
        Assert.Equal(Xml, details.Xml);
    }

    [Fact]
    public async Task GetEntryAsync_StoredEntry_ReturnsItWithItsXml()
    {
        // Arrange
        var repository = _database.CreateRepository();
        await repository.SaveLogsAsync([DetailedEntry(1, "Disk error")], "Session_A", Ct);
        var (logs, _) = await repository.GetLogsAsync(1, 10, cancellationToken: Ct);
        var id = Assert.Single(logs).Id!.Value;

        // Act
        var entry = await repository.GetEntryAsync(id, Ct);
        var missing = await repository.GetEntryAsync(id + 1, Ct);

        // Assert
        Assert.Equal(Xml, entry?.Xml);
        Assert.Equal("Disk error", entry?.Message);
        Assert.Null(missing);
    }

    [Fact]
    public async Task DeleteSessionAsync_EntriesWithDetails_DeletesTheDetailsToo()
    {
        // Arrange
        var repository = _database.CreateRepository();
        await repository.SaveLogsAsync([DetailedEntry(1, "A"), DetailedEntry(2, "B")], "Session_A", Ct);
        await repository.SaveLogsAsync([DetailedEntry(3, "C")], "Session_B", Ct);

        // Act
        await repository.DeleteSessionAsync("Session_A");

        // Assert: ON DELETE CASCADE is enforced (SQLite needs foreign keys enabled for that).
        await using var context = await _database.Factory.CreateDbContextAsync(Ct);
        Assert.Equal(1, await context.LogEntryDetails.CountAsync(Ct));
    }

    [Fact]
    public async Task FullTextIndex_SavedAndDeletedEntries_FollowsTheTable()
    {
        // Arrange
        var repository = _database.CreateRepository();
        await repository.SaveLogsAsync(
            [
                DetailedEntry(1, "Ошибка доступа к диску"),
                DetailedEntry(2, "Service started", """{"ServiceName":"Служба печати"}"""),
                DetailedEntry(3, "Unrelated")
            ],
            "Session_A",
            Ct);

        // Act
        var byMessagePrefix = await MatchAsync("доступ*");
        var byEventData = await MatchAsync("печати");
        await repository.DeleteSessionAsync("Session_A");
        var afterDelete = await MatchAsync("доступ*");

        // Assert
        Assert.Single(byMessagePrefix);
        Assert.Single(byEventData);
        Assert.Empty(afterDelete);
    }

    [Fact]
    public async Task SaveLogsAsync_SameKindOfEventAtDifferentTimes_ExtendsTheSeenRange()
    {
        // Arrange
        var repository = _database.CreateRepository();
        var start = TestLogs.BaseTime;

        // Act
        await repository.SaveLogsAsync([TestLogs.Entry(1, message: "Error 5", timestamp: start.AddHours(1))], "Session_A", Ct);
        await repository.SaveLogsAsync([TestLogs.Entry(2, message: "Error 6", timestamp: start.AddHours(2))], "Session_B", Ct);
        await repository.SaveLogsAsync([TestLogs.Entry(3, message: "Error 7", timestamp: start)], "Session_C", Ct);

        // Assert: the three messages differ only in a number, so they are one kind of event.
        await using var context = await _database.Factory.CreateDbContextAsync(Ct);
        var seen = await context.SeenEventTypes.SingleAsync(Ct);
        Assert.Equal(start, seen.FirstSeen);
        Assert.Equal(start.AddHours(2), seen.LastSeen);
    }

    [Fact]
    public async Task InitializeAsync_EntriesWithoutFingerprint_ComputesThemAndRecordsFirstSeen()
    {
        // Arrange: an entry as stored by a version before fingerprints.
        await _database.ExecuteAsync(
            """
            INSERT INTO "LogEntries" ("Timestamp", "Level", "Message", "EventId", "Source", "LogName", "CreatedAt", "SessionId")
            VALUES ('2025-12-20 10:00:00', 'Error', 'Old entry 42', 7000, 'Service Control Manager', 'System',
                    '2025-12-20 10:00:01', 'Session_Old');
            """);

        // Act
        await _database.CreateInitializer().InitializeAsync(Ct);

        // Assert
        var expected = EventFingerprint.Compute("System", "Service Control Manager", 7000, "Old entry 42");
        var fingerprints = await _database.QueryStringsAsync("""SELECT "Fingerprint" FROM "LogEntries" """);
        Assert.Equal(expected, Assert.Single(fingerprints));

        var seen = await _database.QueryStringsAsync("""SELECT "Fingerprint" || '|' || "FirstSeen" FROM "SeenEventTypes" """);
        Assert.Equal($"{expected}|2025-12-20 10:00:00", Assert.Single(seen));
    }

    private Task<List<string>> MatchAsync(string match) =>
        _database.QueryStringsAsync(
            $"""SELECT CAST(rowid AS TEXT) FROM "LogEntriesFts" WHERE "LogEntriesFts" MATCH '{match}'""");

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }
}
