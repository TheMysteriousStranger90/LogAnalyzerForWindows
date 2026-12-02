namespace LogAnalyzerForWindows.Models;

/// <summary>
/// What a common event means and what to do about it (from <c>Resources/EventKnowledge.json</c>).
/// </summary>
/// <param name="Providers">The provider names the entry applies to (the first is the usual one).</param>
/// <param name="Severity">How much attention it needs: Info, Low, Medium, High or Critical.</param>
/// <param name="Link">Documentation, when there is a page for exactly this event.</param>
internal sealed record EventKnowledgeEntry(
    IReadOnlyList<string> Providers,
    int EventId,
    string Severity,
    string Title,
    string Meaning,
    string Action,
    Uri? Link);
