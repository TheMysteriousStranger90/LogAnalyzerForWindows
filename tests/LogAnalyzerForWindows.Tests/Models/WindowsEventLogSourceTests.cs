using LogAnalyzerForWindows.Models.Reader;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzerForWindows.Tests.Models;

public sealed class WindowsEventLogSourceTests
{
    private const long AuditFailureKeyword = 0x10000000000000;
    private const long AuditSuccessKeyword = 0x20000000000000;

    [Theory]
    [InlineData((byte)1, null, "Error")] // Critical
    [InlineData((byte)2, null, "Error")]
    [InlineData((byte)3, null, "Warning")]
    [InlineData((byte)4, null, "Information")]
    [InlineData((byte)0, null, "Information")] // LogAlways
    [InlineData((byte)5, null, "Information")] // Verbose
    [InlineData((byte)9, null, "Other")]
    [InlineData((byte)0, AuditSuccessKeyword, "AuditSuccess")]
    [InlineData((byte)0, AuditFailureKeyword, "AuditFailure")]
    public void MapLevel_LevelAndKeywords_ReturnsStoredLevelName(byte level, long? keywords, string expected)
    {
        // Act
        var mapped = WindowsEventLogSource.MapLevel(level, keywords);

        // Assert
        Assert.Equal(expected, mapped);
    }

    [Fact]
    public void BuildQuery_ErrorWithPeriod_FiltersLevelAndTimeInXPath()
    {
        // Act
        var query = WindowsEventLogSource.BuildQuery("Error", TimeSpan.FromHours(1));

        // Assert
        Assert.Equal("*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 3600000]]]", query);
    }

    [Fact]
    public void BuildQuery_AuditFailureWithoutPeriod_FiltersKeyword()
    {
        // Act
        var query = WindowsEventLogSource.BuildQuery("AuditFailure", period: null);

        // Assert
        Assert.Equal("*[System[(band(Keywords,4503599627370496))]]", query);
    }

    [Fact]
    public void Constructor_UnknownLevel_Throws()
    {
        // Act and Assert
        Assert.Throws<ArgumentException>(() => new WindowsEventLogSource(
            "System", "Critical", TimeSpan.FromHours(1), NullLogger<WindowsEventLogSource>.Instance));
    }

    [Theory]
    [InlineData("Security", new[] { "AuditSuccess", "AuditFailure" })]
    [InlineData("System", new[] { "Error", "Warning", "Information" })]
    public void GetLevelsForLog_LogName_ReturnsItsLevels(string logName, string[] expected)
    {
        // Act
        var levels = WindowsEventLogSource.GetLevelsForLog(logName);

        // Assert
        Assert.Equal(expected, levels);
    }

    /// <summary>
    /// Integration test against the real System log: the XPath query is accepted by the event log service,
    /// history is read and the live subscription starts without error.
    /// </summary>
    [Fact]
    public async Task ReadAsync_SystemLog_ReadsHistoryThenWaitsForNewEvents()
    {
        // Arrange
        var source = new WindowsEventLogSource(
            "System", "Information", TimeSpan.FromDays(30), NullLogger<WindowsEventLogSource>.Instance);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        var received = new List<LogAnalyzerForWindows.Models.LogEntry>();

        // Act
        try
        {
            await foreach (var batch in source.ReadAsync(cts.Token))
            {
                received.AddRange(batch);
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Expected: the live part runs until cancelled.
        }

        // Assert
        Assert.NotEmpty(received);
        Assert.All(received, entry =>
        {
            Assert.Equal("Information", entry.Level);
            Assert.Equal("System", entry.LogName);
            Assert.NotNull(entry.RecordId);
            Assert.StartsWith("<Event ", entry.Xml, StringComparison.Ordinal);
            Assert.Equal(16, entry.Fingerprint?.Length);
            Assert.False(string.IsNullOrEmpty(entry.Computer));
        });
        Assert.Equal(received.Count, received.Select(e => e.RecordId).Distinct().Count());
    }
}
