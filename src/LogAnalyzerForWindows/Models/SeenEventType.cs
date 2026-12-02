namespace LogAnalyzerForWindows.Models;

/// <summary>
/// When a kind of event was first and last seen on this computer.
/// </summary>
/// <remarks>
/// Kept when old entries are deleted, so a kind of event seen months ago is not reported as new again.
/// Only events read from this computer's logs are recorded (not imported files).
/// Times are local, like <see cref="LogEntryEntity.Timestamp"/>.
/// </remarks>
internal sealed class SeenEventType
{
    public string Fingerprint { get; set; } = string.Empty;
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
}
