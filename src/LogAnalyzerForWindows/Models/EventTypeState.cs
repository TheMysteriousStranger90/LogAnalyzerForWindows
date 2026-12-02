namespace LogAnalyzerForWindows.Models;

/// <summary>
/// The user's mark for a kind of event, by fingerprint.
/// </summary>
internal sealed class EventTypeState
{
    public string Fingerprint { get; set; } = string.Empty;
    public EventTypeMark Mark { get; set; }
    public DateTime ChangedAt { get; set; }
}
