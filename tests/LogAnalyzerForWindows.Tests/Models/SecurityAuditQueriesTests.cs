using System.Diagnostics.Eventing.Reader;
using LogAnalyzerForWindows.Models.Reader;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzerForWindows.Tests.Models;

public sealed class SecurityAuditQueriesTests : IDisposable
{
    private readonly TempDirectory _files = new();

    public static TheoryData<string> AllQueries()
    {
        var data = new TheoryData<string>();
        foreach (var period in new TimeSpan?[] { TimeSpan.FromDays(7), null })
        {
            data.Add(SecurityAuditQueries.FailedLogons(period));
            data.Add(SecurityAuditQueries.RemoteLogons(period));
            data.Add(SecurityAuditQueries.SpecialPrivileges(period));
            data.Add(SecurityAuditQueries.AccountChanges(period));
        }

        return data;
    }

    [Fact]
    public void FailedLogons_Period_FiltersByEventIdAndTime()
    {
        // Act and Assert
        Assert.Equal(
            "*[System[EventID=4625 and TimeCreated[timediff(@SystemTime) <= 3600000]]]",
            SecurityAuditQueries.FailedLogons(TimeSpan.FromHours(1)));
    }

    /// <summary>
    /// The event log service rejects an invalid XPath when the query runs; any log file will do to check it
    /// (a System log export needs no administrator rights).
    /// </summary>
    [Theory]
    [MemberData(nameof(AllQueries))]
    public void Query_RunAgainstAnEventLogFile_IsAccepted(string xpath)
    {
        // Arrange
        var path = TestEvtx.ExportNewestSystemEvents(_files.Path, 20);

        // Act
        var exception = Record.Exception(() =>
        {
            using var reader = new EventLogReader(new EventLogQuery(path, PathType.FilePath, xpath));
            using var record = reader.ReadEvent();
        });

        // Assert
        Assert.Null(exception);
    }

    [Fact]
    public async Task ReadAsync_FileWithoutSecurityEvents_ReturnsNoEvents()
    {
        // Arrange
        var path = TestEvtx.ExportNewestSystemEvents(_files.Path, 20);
        var service = new SecurityAuditService(NullLogger<SecurityAuditService>.Instance);

        // Act
        var result = await service.ReadAsync(path, period: null, TestContext.Current.CancellationToken);

        // Assert
        Assert.Empty(result.Events);
        Assert.False(result.LimitReached);
    }

    public void Dispose() => _files.Dispose();
}
