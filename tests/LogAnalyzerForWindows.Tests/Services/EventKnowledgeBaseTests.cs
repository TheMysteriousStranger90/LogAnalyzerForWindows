using LogAnalyzerForWindows.Services;

namespace LogAnalyzerForWindows.Tests.Services;

public sealed class EventKnowledgeBaseTests
{
    private static readonly string[] Severities = ["Info", "Low", "Medium", "High", "Critical"];

    private readonly EventKnowledgeBase _knowledgeBase = new();

    [Fact]
    public void Entries_EmbeddedFile_LoadsCompleteEntriesWithoutDuplicates()
    {
        // Act (a duplicate provider + event ID throws while loading)
        var entries = _knowledgeBase.Entries;

        // Assert
        Assert.True(entries.Count >= 90, $"Only {entries.Count} entries");
        Assert.All(entries, entry =>
        {
            Assert.NotEmpty(entry.Providers);
            Assert.False(string.IsNullOrWhiteSpace(entry.Title));
            Assert.False(string.IsNullOrWhiteSpace(entry.Meaning));
            Assert.False(string.IsNullOrWhiteSpace(entry.Action));
            Assert.Contains(entry.Severity, Severities);
            if (entry.Link is { } link)
            {
                Assert.Equal("https://learn.microsoft.com", link.GetLeftPart(UriPartial.Authority));
            }
        });
    }

    [Theory]
    [InlineData("Service Control Manager", 7031, "A service terminated unexpectedly (recovery action taken)")]
    [InlineData("service control manager", 7031, "A service terminated unexpectedly (recovery action taken)")]
    [InlineData("Volsnap", 36, "Shadow copies were aborted because the storage could not grow")]
    [InlineData("BugCheck", 1001, "The computer rebooted after a bug check (blue screen)")]
    [InlineData("Windows Error Reporting", 1001, "Windows Error Reporting fault bucket")]
    public void Find_KnownProviderAndId_ReturnsTheEntry(string provider, int eventId, string expectedTitle)
    {
        // Act
        var entry = _knowledgeBase.Find(provider, eventId);

        // Assert
        Assert.Equal(expectedTitle, entry?.Title);
    }

    [Theory]
    [InlineData("Some Application", 7031)] // known ID, other provider: never matched by ID alone
    [InlineData("Service Control Manager", 99999)]
    [InlineData(null, 7031)]
    [InlineData("Service Control Manager", null)]
    public void Find_UnknownEvent_ReturnsNull(string? provider, int? eventId)
    {
        // Act and Assert
        Assert.Null(_knowledgeBase.Find(provider, eventId));
    }
}
