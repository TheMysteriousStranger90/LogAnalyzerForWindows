using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Log entries for tests.
/// </summary>
internal static class TestLogs
{
    public static readonly DateTime BaseTime = new(2026, 3, 4, 10, 0, 0, DateTimeKind.Local);

    public static LogEntry Entry(
        long recordId,
        string level = "Error",
        string? message = null,
        int eventId = 1000,
        string source = "TestSource",
        DateTime? timestamp = null) => new()
        {
            RecordId = recordId,
            LogName = "System",
            Timestamp = timestamp ?? BaseTime.AddMinutes(recordId),
            Level = level,
            Message = message ?? $"Message {recordId}",
            EventId = eventId,
            Source = source
        };

    public static List<LogEntry> Entries(int count, string level = "Error") =>
        [.. Enumerable.Range(1, count).Select(i => Entry(i, level))];
}
