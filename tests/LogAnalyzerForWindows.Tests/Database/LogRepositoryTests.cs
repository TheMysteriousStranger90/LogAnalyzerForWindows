using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.Database;

public sealed class LogRepositoryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveLogsAsync_Entries_StoresCreatedAtFromTimeProvider()
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        var now = new DateTimeOffset(2026, 3, 4, 12, 30, 0, TimeSpan.Zero);
        var repository = database.CreateRepository(new FakeTimeProvider(now));

        // Act
        await repository.SaveLogsAsync(TestLogs.Entries(2), "Session_A", Ct);

        // Assert
        await using var context = await database.Factory.CreateDbContextAsync(Ct);
        var createdAt = await context.LogEntries.Select(e => e.CreatedAt).Distinct().ToListAsync(Ct);
        Assert.Equal(now.UtcDateTime, Assert.Single(createdAt));
    }

    [Fact]
    public async Task GetLogsAsync_SavedEntry_ReturnsRecordIdAndLogName()
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        var repository = database.CreateRepository();
        await repository.SaveLogsAsync([TestLogs.Entry(42)], "Session_A", Ct);

        // Act
        var (logs, _) = await repository.GetLogsAsync(1, 10, cancellationToken: Ct);

        // Assert
        var log = Assert.Single(logs);
        Assert.Equal(42, log.RecordId);
        Assert.Equal("System", log.LogName);
    }

    [Theory]
    [InlineData("%", "100% done")]
    [InlineData("_", "file_name.txt")]
    [InlineData("\\", @"C:\Windows")]
    public async Task GetLogsAsync_SearchWithLikeWildcard_MatchesTheCharacterLiterally(string search, string expected)
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        var repository = database.CreateRepository();
        await repository.SaveLogsAsync(
            [
                TestLogs.Entry(1, message: "100% done"),
                TestLogs.Entry(2, message: "100 percent"),
                TestLogs.Entry(3, message: "file_name.txt"),
                TestLogs.Entry(4, message: "filename.txt"),
                TestLogs.Entry(5, message: @"C:\Windows")
            ],
            "Session_A", Ct);

        // Act
        var (logs, total) = await repository.GetLogsAsync(1, 10, new LogFilter { SearchText = search }, Ct);

        // Assert
        Assert.Equal(1, total);
        Assert.Equal(expected, Assert.Single(logs).Message);
    }

    [Fact]
    public async Task GetLogsAsync_SecondPage_ReturnsNewestFirstWithTotalCount()
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        var repository = database.CreateRepository();
        await repository.SaveLogsAsync(TestLogs.Entries(5), "Session_A", Ct);

        // Act
        var (logs, total) = await repository.GetLogsAsync(pageNumber: 2, pageSize: 2, cancellationToken: Ct);

        // Assert
        Assert.Equal(5, total);
        Assert.Equal([3L, 2L], logs.Select(l => l.RecordId!.Value));
    }

    [Fact]
    public async Task GetSessionLogsAsync_TwoSessions_ReturnsOnlyThatSessionOldestFirst()
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        var repository = database.CreateRepository();
        await repository.SaveLogsAsync([TestLogs.Entry(3), TestLogs.Entry(1), TestLogs.Entry(2)], "Session_A", Ct);
        await repository.SaveLogsAsync([TestLogs.Entry(10)], "Session_B", Ct);

        // Act
        var logs = await repository.GetSessionLogsAsync("Session_A", Ct);

        // Assert
        Assert.Equal([1L, 2L, 3L], logs.Select(l => l.RecordId!.Value));
    }

    [Fact]
    public async Task GetDetailedStatisticsAsync_MixedLevels_CountsEachLevel()
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        var repository = database.CreateRepository();
        await repository.SaveLogsAsync(
            [
                TestLogs.Entry(1, "Error"),
                TestLogs.Entry(2, "Error"),
                TestLogs.Entry(3, "Warning"),
                TestLogs.Entry(4, "Information"),
                TestLogs.Entry(5, "AuditFailure"),
                TestLogs.Entry(6, "Other")
            ],
            "Session_A", Ct);

        // Act
        var stats = await repository.GetDetailedStatisticsAsync("Session_A", cancellationToken: Ct);

        // Assert
        Assert.Equal(6, stats.TotalLogs);
        Assert.Equal(2, stats.ErrorCount);
        Assert.Equal(1, stats.WarningCount);
        Assert.Equal(1, stats.InformationCount);
        Assert.Equal(1, stats.AuditFailureCount);
        Assert.Equal(1, stats.OtherCount);
    }

    [Fact]
    public async Task DeleteSessionAsync_TwoSessions_DeletesOnlyThatSession()
    {
        // Arrange
        using var database = await TempSqliteDatabase.CreateMigratedAsync();
        var repository = database.CreateRepository();
        await repository.SaveLogsAsync(TestLogs.Entries(3), "Session_A", Ct);
        await repository.SaveLogsAsync(TestLogs.Entries(2), "Session_B", Ct);

        // Act
        var deleted = await repository.DeleteSessionAsync("Session_A");

        // Assert
        Assert.Equal(3, deleted);
        Assert.Equal(["Session_B"], await repository.GetSessionIdsAsync());
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("100%", "100\\%")]
    [InlineData("a_b", "a\\_b")]
    [InlineData("C:\\dir", "C:\\\\dir")]
    public void EscapeLikePattern_SpecialCharacters_AreEscapedWithBackslash(string input, string expected)
    {
        // Act
        var escaped = LogRepository.EscapeLikePattern(input);

        // Assert
        Assert.Equal(expected, escaped);
    }
}
