namespace LogAnalyzerForWindows.Models;

/// <summary>
/// When a kind of event was first and last seen on this computer, and when the application first recorded it.
/// </summary>
/// <remarks>
/// Kept when old entries are deleted, so a kind of event seen months ago is not reported as new again.
/// Only events read from this computer's logs are recorded (not imported files).
/// <see cref="FirstSeen"/> and <see cref="LastSeen"/> are event times (local, like <see cref="LogEntryEntity.Timestamp"/>);
/// <see cref="FirstRecordedAt"/> is when the first entry was stored (UTC, like <see cref="LogEntryEntity.CreatedAt"/>).
/// A kind of event is new for a session when the session recorded it first: reading the same old events again in a
/// later session does not make them new.
/// </remarks>
internal sealed class SeenEventType
{
    public string Fingerprint { get; set; } = string.Empty;
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public DateTime FirstRecordedAt { get; set; }
}
