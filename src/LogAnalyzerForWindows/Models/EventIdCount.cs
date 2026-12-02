using System.ComponentModel;

namespace LogAnalyzerForWindows.Models;

/// <summary>
/// Number of entries with one event id.
/// </summary>
/// <remarks>Immutable, so the statistics cache can hand out the same instance without copying.</remarks>
[ImmutableObject(true)]
internal sealed record EventIdCount(int EventId, int Count);
