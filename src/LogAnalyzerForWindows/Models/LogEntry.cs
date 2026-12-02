using System.Globalization;
using System.Text.Json.Serialization;
using LogAnalyzerForWindows.Models.Reader;

namespace LogAnalyzerForWindows.Models;

/// <summary>
/// One event log entry.
/// </summary>
/// <remarks>
/// <see cref="Timestamp"/> is local time, as in all entries stored so far.
/// <see cref="RecordId"/> is unique within <see cref="LogName"/>; both are null for entries stored by older versions.
/// <see cref="Xml"/> and the event fields come from the event record; entries stored by older versions have neither.
/// </remarks>
internal sealed record LogEntry
{
    /// <summary>Key of the stored entry; null until the entry is saved.</summary>
    [JsonIgnore]
    public int? Id { get; init; }

    public long? RecordId { get; init; }
    public string? LogName { get; init; }
    public DateTime? Timestamp { get; init; }
    public string? Level { get; init; }
    public string? Message { get; init; }
    public int? EventId { get; init; }
    public string? Source { get; init; }

    /// <summary>The computer that logged the event.</summary>
    public string? Computer { get; init; }

    /// <summary>Identifies repeats of the same kind of event (see <see cref="EventFingerprint"/>).</summary>
    [JsonIgnore]
    public string? Fingerprint { get; init; }

    /// <summary>The EventData / UserData fields as a JSON object (see <see cref="EventRecordMapper"/>).</summary>
    [JsonIgnore]
    public string? EventDataJson { get; init; }

    /// <summary>The full event XML; only set while an entry travels from the reader to the database.</summary>
    [JsonIgnore]
    public string? Xml { get; init; }

    /// <summary>The event fields, for export.</summary>
    public IReadOnlyDictionary<string, string>? EventData =>
        EventDataJson is null ? null : EventRecordMapper.FromJson(EventDataJson);

    public override string ToString()
    {
        var timestampStr = Timestamp?.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) ?? "N/A";
        var levelStr = Level ?? "N/A";
        var eventIdStr = EventId.HasValue ? $"[{EventId}]" : "";
        var sourceStr = !string.IsNullOrEmpty(Source) ? $"({Source})" : "";
        return $"{timestampStr} {levelStr} {eventIdStr} {sourceStr} {Message}";
    }
}
