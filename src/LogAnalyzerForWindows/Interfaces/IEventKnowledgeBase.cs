using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

internal interface IEventKnowledgeBase
{
    /// <summary>
    /// The reference entry for an event, matched by provider (case-insensitive) and event ID; null when there is none.
    /// </summary>
    /// <remarks>Never matched by event ID alone: the same ID means different things for different providers.</remarks>
    EventKnowledgeEntry? Find(string? provider, int? eventId);
}
