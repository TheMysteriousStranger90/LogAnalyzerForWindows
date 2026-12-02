using System.ComponentModel;

namespace LogAnalyzerForWindows.Models;

/// <summary>
/// Number of entries written by one event source.
/// </summary>
/// <remarks>Immutable, so the statistics cache can hand out the same instance without copying.</remarks>
[ImmutableObject(true)]
internal sealed record SourceCount(string Source, int Count);
