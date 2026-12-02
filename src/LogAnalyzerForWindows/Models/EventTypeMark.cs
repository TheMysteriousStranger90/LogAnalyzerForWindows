namespace LogAnalyzerForWindows.Models;

/// <summary>
/// How the user marked a kind of event (all events with one fingerprint).
/// </summary>
internal enum EventTypeMark
{
    /// <summary>Acknowledged: shown, but never reported as new.</summary>
    Known,

    /// <summary>Noise: stored, but hidden from the monitoring output and the history.</summary>
    Muted
}
