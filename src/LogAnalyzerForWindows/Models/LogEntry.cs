using System.Globalization;

namespace LogAnalyzerForWindows.Models;

/// <summary>
/// One event log entry.
/// </summary>
/// <remarks>
/// <see cref="Timestamp"/> is local time, as in all entries stored so far.
/// <see cref="RecordId"/> is unique within <see cref="LogName"/>; both are null for entries stored by older versions.
/// </remarks>
internal sealed record LogEntry
{
    public long? RecordId { get; init; }
    public string? LogName { get; init; }
    public DateTime? Timestamp { get; init; }
    public string? Level { get; init; }
    public string? Message { get; init; }
    public int? EventId { get; init; }
    public string? Source { get; init; }

    public override string ToString()
    {
        var timestampStr = Timestamp?.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) ?? "N/A";
        var levelStr = Level ?? "N/A";
        var eventIdStr = EventId.HasValue ? $"[{EventId}]" : "";
        var sourceStr = !string.IsNullOrEmpty(Source) ? $"({Source})" : "";
        return $"{timestampStr} {levelStr} {eventIdStr} {sourceStr} {Message}";
    }
}
