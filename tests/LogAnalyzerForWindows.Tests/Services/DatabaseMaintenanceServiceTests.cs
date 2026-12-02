using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.Services;

public sealed class DatabaseMaintenanceServiceTests : IAsyncLifetime
{
    private const long Megabyte = 1024L * 1024L;

    // FakeTimeProvider's local time zone is UTC, so local and UTC cut-offs are the same.
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;
    private DatabaseMaintenanceService _service = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository(_time);
        _service = new DatabaseMaintenanceService(
            _database.Factory,
            TestServices.CreateStatistics(_repository),
            _time,
            NullLogger<DatabaseMaintenanceService>.Instance);
    }

    // About 12 KB each (message, full-text index and XML), so a few hundred exceed a megabyte.
    private static List<LogEntry> LargeEntries(int first, int count) =>
    [
        .. Enumerable.Range(first, count).Select(i =>
            TestLogs.Entry(i, message: $"Entry {i} " + string.Join(' ', Enumerable.Repeat($"word{i}", 600))) with
            {
                Xml = new string('x', 6000)
            })
    ];

    private static RetentionSettings Retention(int keepDays, int maxMb) => new() { KeepDays = keepDays, MaxDatabaseSizeMb = maxMb };

    [Fact]
    public async Task ApplyRetentionAsync_EntriesOlderThanKeptPeriod_DeletesThemButKeepsMarksAndSeenKinds()
    {
        // Arrange
        var old = TestLogs.Entry(1, message: "Old kind", timestamp: new DateTime(2026, 1, 1, 10, 0, 0)) with { Xml = "<Event />" };
        var recent = TestLogs.Entry(2, message: "Recent kind", timestamp: new DateTime(2026, 3, 1, 10, 0, 0)) with { Xml = "<Event />" };
        await _repository.SaveLogsAsync([old, recent], "Session_A", Ct);
        var oldFingerprint = EventFingerprint.Compute(old.LogName, old.Source, old.EventId, old.Message);
        await _repository.SetEventTypeMarkAsync(oldFingerprint, EventTypeMark.Muted, Ct);

        // Act
        var result = await _service.ApplyRetentionAsync(Retention(keepDays: 30, maxMb: 0), Ct);

        // Assert
        Assert.Equal(1, result.DeletedByAge);
        await using var context = await _database.Factory.CreateDbContextAsync(Ct);
        Assert.Equal("Recent kind", (await context.LogEntries.SingleAsync(Ct)).Message);
        Assert.Equal(1, await context.LogEntryDetails.CountAsync(Ct));
        Assert.Contains(oldFingerprint, await _repository.GetRecordedFingerprintsAsync(Ct));
        Assert.Equal(EventTypeMark.Muted, (await _repository.GetEventTypeMarksAsync(Ct))[oldFingerprint]);
    }

    [Fact]
    public async Task ApplyRetentionAsync_NoLimits_DeletesNothing()
    {
        // Arrange
        await _repository.SaveLogsAsync([TestLogs.Entry(1, timestamp: new DateTime(2000, 1, 1))], "Session_A", Ct);

        // Act
        var result = await _service.ApplyRetentionAsync(Retention(keepDays: 0, maxMb: 0), Ct);

        // Assert
        Assert.Equal(0, result.Deleted);
        Assert.False(result.Compacted);
    }

    [Fact]
    public async Task ApplyRetentionAsync_OverSizeLimit_DeletesTheOldestUntilUnderTheLimit()
    {
        // Arrange: about 300 x 12 KB, well over 2 MB.
        var entries = LargeEntries(first: 1, count: 300);
        await _repository.SaveLogsAsync(entries, "Session_A", Ct);

        // Act
        var result = await _service.ApplyRetentionAsync(Retention(keepDays: 0, maxMb: 2), Ct);

        // Assert
        Assert.InRange(result.DeletedBySize, 1, 299);
        Assert.True(result.Compacted);
        Assert.True(result.SizeBytes <= 2 * Megabyte, $"Size after retention: {result.SizeBytes} bytes");

        await using var context = await _database.Factory.CreateDbContextAsync(Ct);
        var recordIds = await context.LogEntries.Select(e => e.RecordId).ToListAsync(Ct);
        Assert.Contains(300L, recordIds); // the newest is kept
        Assert.DoesNotContain(1L, recordIds); // the oldest went first
    }

    [Fact]
    public async Task ApplyRetentionAsync_SecondDeletionTheSameDay_CompactsOnlyOncePerDay()
    {
        // Arrange
        await _repository.SaveLogsAsync([TestLogs.Entry(1, timestamp: new DateTime(2026, 1, 1))], "Session_A", Ct);
        var first = await _service.ApplyRetentionAsync(Retention(30, 0), Ct);
        await _repository.SaveLogsAsync([TestLogs.Entry(2, timestamp: new DateTime(2026, 1, 2))], "Session_B", Ct);

        // Act
        var sameDay = await _service.ApplyRetentionAsync(Retention(30, 0), Ct);
        await _repository.SaveLogsAsync([TestLogs.Entry(3, timestamp: new DateTime(2026, 1, 3))], "Session_C", Ct);
        _time.Advance(TimeSpan.FromDays(1));
        var nextDay = await _service.ApplyRetentionAsync(Retention(30, 0), Ct);

        // Assert
        Assert.True(first.Compacted);
        Assert.Equal(1, sameDay.Deleted);
        Assert.False(sameDay.Compacted);
        Assert.True(nextDay.Compacted);
    }

    [Fact]
    public async Task ApplyRetentionAsync_SizeLimitAfterACompactionTheSameDay_CompactsAgain()
    {
        // Arrange: a deletion by age compacts first.
        await _repository.SaveLogsAsync([TestLogs.Entry(1, timestamp: new DateTime(2026, 1, 1))], "Session_Old", Ct);
        var byAge = await _service.ApplyRetentionAsync(Retention(keepDays: 30, maxMb: 0), Ct);
        var entries = LargeEntries(first: 2, count: 300);
        await _repository.SaveLogsAsync(entries, "Session_A", Ct);

        // Act: minutes later, over the size limit.
        var bySize = await _service.ApplyRetentionAsync(Retention(keepDays: 0, maxMb: 2), Ct);

        // Assert: the file shrinks at once, so the size shown is within the limit.
        Assert.True(byAge.Compacted);
        Assert.True(bySize.DeletedBySize > 0);
        Assert.True(bySize.Compacted);
        Assert.True(bySize.SizeBytes <= 2 * Megabyte, $"Size after retention: {bySize.SizeBytes} bytes");
    }

    public ValueTask DisposeAsync()
    {
        _service.Dispose();
        _database.Dispose();
        return ValueTask.CompletedTask;
    }
}
