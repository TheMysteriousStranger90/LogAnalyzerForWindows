using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.Database;

public sealed class EventGroupTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Two kinds of events: the disk messages differ only in a number.
    private static LogEntry Disk(long recordId, int code) => TestLogs.Entry(recordId, message: $"Disk failed {code}", eventId: 7);

    private static LogEntry Service(long recordId) => TestLogs.Entry(recordId, message: "Service stopped", eventId: 7036);

    private static string Fingerprint(LogEntry entry) =>
        EventFingerprint.Compute(entry.LogName, entry.Source, entry.EventId, entry.Message);

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository(_time);
    }

    [Fact]
    public async Task GetEventGroupsAsync_RepeatedEvents_OneGroupPerKindWithCountsAndTimes()
    {
        // Arrange
        await _repository.SaveLogsAsync([Disk(1, 5), Disk(2, 7), Service(3)], "Session_A", Ct);

        // Act
        var (groups, total) = await _repository.GetEventGroupsAsync(LogFilter.None, 100, Ct);

        // Assert: the most recent kind first.
        Assert.Equal(2, total);
        Assert.Equal([7036, 7], groups.Select(g => g.EventId));
        var disk = groups[1];
        Assert.Equal(2, disk.Count);
        Assert.Equal(TestLogs.BaseTime.AddMinutes(1), disk.FirstSeen);
        Assert.Equal(TestLogs.BaseTime.AddMinutes(2), disk.LastSeen);
        Assert.Equal("Disk failed 7", disk.Message);
    }

    [Fact]
    public async Task GetEventGroupsAsync_KindRecordedInAnEarlierSession_IsNewOnlyInThatSession()
    {
        // Arrange
        await _repository.SaveLogsAsync([Disk(1, 5)], "Session_A", Ct);
        _time.Advance(TimeSpan.FromHours(1));
        await _repository.SaveLogsAsync([Disk(1, 5), Service(2)], "Session_B", Ct); // the disk event is read again

        // Act
        var (inA, _) = await _repository.GetEventGroupsAsync(new LogFilter { SessionId = "Session_A" }, 100, Ct);
        var (inB, _) = await _repository.GetEventGroupsAsync(new LogFilter { SessionId = "Session_B" }, 100, Ct);

        // Assert
        Assert.True(Assert.Single(inA).IsNew);
        Assert.False(inB.Single(g => g.EventId == 7).IsNew);
        Assert.True(inB.Single(g => g.EventId == 7036).IsNew);
    }

    [Fact]
    public async Task GetEventGroupsAsync_AllSessions_NewMeansRecordedInTheLast24Hours()
    {
        // Arrange
        await _repository.SaveLogsAsync([Disk(1, 5)], "Session_A", Ct);
        var (justRecorded, _) = await _repository.GetEventGroupsAsync(LogFilter.None, 100, Ct);

        // Act
        _time.Advance(TimeSpan.FromDays(2));
        var (twoDaysLater, _) = await _repository.GetEventGroupsAsync(LogFilter.None, 100, Ct);

        // Assert
        Assert.True(Assert.Single(justRecorded).IsNew);
        Assert.False(Assert.Single(twoDaysLater).IsNew);
    }

    [Fact]
    public async Task SetEventTypeMarkAsync_Known_IsNeverNew()
    {
        // Arrange
        await _repository.SaveLogsAsync([Disk(1, 5)], "Session_A", Ct);

        // Act
        await _repository.SetEventTypeMarkAsync(Fingerprint(Disk(1, 5)), EventTypeMark.Known, Ct);

        // Assert
        var (groups, _) = await _repository.GetEventGroupsAsync(LogFilter.None, 100, Ct);
        var group = Assert.Single(groups);
        Assert.False(group.IsNew);
        Assert.Equal("Known", group.Status);
    }

    [Fact]
    public async Task SetEventTypeMarkAsync_Muted_HiddenUnlessMutedAreIncluded()
    {
        // Arrange
        await _repository.SaveLogsAsync([Disk(1, 5), Disk(2, 6), Service(3)], "Session_A", Ct);
        var withoutMuted = new LogFilter { IncludeMuted = false };

        // Act
        await _repository.SetEventTypeMarkAsync(Fingerprint(Disk(1, 5)), EventTypeMark.Muted, Ct);

        // Assert
        var (groups, _) = await _repository.GetEventGroupsAsync(withoutMuted, 100, Ct);
        Assert.Equal(7036, Assert.Single(groups).EventId);
        var (entries, total) = await _repository.GetLogsAsync(1, 10, withoutMuted, Ct);
        Assert.Equal(1, total);
        Assert.Equal(7036, Assert.Single(entries).EventId);
        var (_, allTotal) = await _repository.GetLogsAsync(1, 10, LogFilter.None, Ct);
        Assert.Equal(3, allTotal);
        var (allGroups, _) = await _repository.GetEventGroupsAsync(LogFilter.None, 100, Ct);
        var muted = allGroups.Single(g => g.EventId == 7);
        Assert.Equal("Muted", muted.Status);
        Assert.False(muted.IsNew);
    }

    [Fact]
    public async Task SetEventTypeMarkAsync_NullAfterMute_ShowsTheKindAgain()
    {
        // Arrange
        await _repository.SaveLogsAsync([Disk(1, 5)], "Session_A", Ct);
        var fingerprint = Fingerprint(Disk(1, 5));
        await _repository.SetEventTypeMarkAsync(fingerprint, EventTypeMark.Muted, Ct);

        // Act
        await _repository.SetEventTypeMarkAsync(fingerprint, null, Ct);

        // Assert
        Assert.Empty(await _repository.GetEventTypeMarksAsync(Ct));
        var (groups, _) = await _repository.GetEventGroupsAsync(new LogFilter { IncludeMuted = false }, 100, Ct);
        Assert.Null(Assert.Single(groups).Mark);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }
}
