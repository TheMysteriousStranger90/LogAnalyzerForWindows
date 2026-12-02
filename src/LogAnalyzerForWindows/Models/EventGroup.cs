namespace LogAnalyzerForWindows.Models;

/// <summary>
/// The stored entries of one kind of event (one fingerprint) within a filter.
/// </summary>
/// <param name="Message">The message of the latest entry.</param>
/// <param name="FirstSeen">The earliest event time within the filter.</param>
/// <param name="LastSeen">The latest event time within the filter.</param>
/// <param name="LatestEntryId">The stored entry the level, source and message come from.</param>
/// <param name="IsNew">
/// First recorded within the selected session (or, for all sessions, in the last 24 hours) and not marked.
/// </param>
internal sealed record EventGroup(
    string Fingerprint,
    string? Level,
    string? Source,
    int? EventId,
    string? LogName,
    string? Message,
    int Count,
    DateTime? FirstSeen,
    DateTime? LastSeen,
    EventTypeMark? Mark,
    bool IsNew,
    int LatestEntryId)
{
    public bool IsMuted => Mark == EventTypeMark.Muted;

    /// <summary>Short status for the list: Known, Muted, NEW or empty.</summary>
    public string Status => Mark switch
    {
        EventTypeMark.Known => "Known",
        EventTypeMark.Muted => "Muted",
        _ => IsNew ? "NEW" : string.Empty
    };
}
