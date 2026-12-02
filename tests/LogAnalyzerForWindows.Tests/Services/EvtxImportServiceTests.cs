using System.Diagnostics.Eventing.Reader;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.Services;

/// <summary>
/// Integration tests: real .evtx files exported from this computer's System log.
/// </summary>
public sealed class EvtxImportServiceTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
    private readonly TempDirectory _files = new();
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository(_time);
    }

    private EvtxImportService CreateService(int batchSize = EvtxImportService.DefaultBatchSize) =>
        new(_repository, TestServices.CreateStatistics(_repository), _time, NullLogger<EvtxImportService>.Instance)
        {
            BatchSize = batchSize
        };

    [Fact]
    public async Task ImportAsync_ExportedLogFile_StoresEveryEventInANewSession()
    {
        // Arrange
        var path = TestEvtx.ExportNewestSystemEvents(_files.Path, 50);
        var expected = TestEvtx.CountEvents(path);
        var reported = 0;

        // Act
        var result = await CreateService(batchSize: 20).ImportAsync(path, new InlineProgress(c => reported = c), Ct);

        // Assert
        Assert.True(expected > 0, "The exported file has no events");
        Assert.Equal(expected, result.Count);
        Assert.Equal(expected, reported);
        Assert.Equal("Import_system_20260304_120000", result.SessionId);

        var stored = await _repository.GetSessionLogsAsync(result.SessionId, Ct);
        Assert.Equal(expected, stored.Count);
        Assert.All(stored, e => Assert.Equal("System", e.LogName));

        await using var context = await _database.Factory.CreateDbContextAsync(Ct);
        Assert.Equal(expected, await context.LogEntryDetails.CountAsync(Ct)); // every event keeps its XML
        Assert.Equal(0, await context.SeenEventTypes.CountAsync(Ct)); // imported events never count as seen here
    }

    [Fact]
    public async Task ImportAsync_CancelledAfterTheFirstBatch_KeepsNothing()
    {
        // Arrange
        var path = TestEvtx.ExportNewestSystemEvents(_files.Path, 50);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var progress = new InlineProgress(_ => cancellation.Cancel());

        // Act and Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService(batchSize: 10).ImportAsync(path, progress, cancellation.Token));
        Assert.Empty(await _repository.GetSessionIdsAsync());
    }

    [Fact]
    public async Task ImportAsync_NotAnEventLogFile_ThrowsAndKeepsNothing()
    {
        // Arrange
        var path = _files.Combine("broken.evtx");
        await File.WriteAllTextAsync(path, "This is not an event log file.", Ct);

        // Act and Assert
        await Assert.ThrowsAnyAsync<EventLogException>(() => CreateService().ImportAsync(path, null, Ct));
        Assert.Empty(await _repository.GetSessionIdsAsync());
    }

    [Theory]
    [InlineData(@"C:\logs\My log (copy).evtx", "Import_Mylogcopy_20260304_120000")]
    [InlineData(@"C:\logs\###.evtx", "Import_File_20260304_120000")]
    public void CreateSessionId_FileName_KeepsOnlySafeCharacters(string path, string expected)
    {
        // Act and Assert
        Assert.Equal(expected, CreateService().CreateSessionId(path));
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        _files.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Reports synchronously (<see cref="Progress{T}"/> posts to the thread pool).</summary>
    private sealed class InlineProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }
}
