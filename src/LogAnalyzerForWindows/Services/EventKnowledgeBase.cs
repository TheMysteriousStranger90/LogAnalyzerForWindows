using System.Collections.Frozen;
using System.Text.Json;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Reference entries for common events, read once from the embedded <c>EventKnowledge.json</c>.
/// </summary>
internal sealed class EventKnowledgeBase : IEventKnowledgeBase
{
    internal const string ResourceName = "EventKnowledge.json";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly Lazy<FrozenDictionary<(string Provider, int EventId), EventKnowledgeEntry>> _entries =
        new(Load);

    /// <summary>All entries, for tests and diagnostics.</summary>
    internal IReadOnlyCollection<EventKnowledgeEntry> Entries => _entries.Value.Values.Distinct().ToList();

    public EventKnowledgeEntry? Find(string? provider, int? eventId)
    {
        if (string.IsNullOrWhiteSpace(provider) || eventId is not { } id)
        {
            return null;
        }

        return _entries.Value.TryGetValue((provider.Trim(), id), out var entry) ? entry : null;
    }

    private static FrozenDictionary<(string Provider, int EventId), EventKnowledgeEntry> Load()
    {
        using var stream = typeof(EventKnowledgeBase).Assembly.GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");

        var entries = JsonSerializer.Deserialize<List<EventKnowledgeEntry>>(stream, JsonOptions) ?? [];

        var byKey = new Dictionary<(string Provider, int EventId), EventKnowledgeEntry>(ProviderAndIdComparer.Instance);
        foreach (var entry in entries)
        {
            foreach (var provider in entry.Providers)
            {
                if (!byKey.TryAdd((provider, entry.EventId), entry))
                {
                    throw new InvalidOperationException($"Duplicate reference entry: {provider} {entry.EventId}.");
                }
            }
        }

        return byKey.ToFrozenDictionary(ProviderAndIdComparer.Instance);
    }

    /// <summary>Provider names compare case-insensitively (logs differ in case, e.g. "volsnap" and "Volsnap").</summary>
    private sealed class ProviderAndIdComparer : IEqualityComparer<(string Provider, int EventId)>
    {
        public static readonly ProviderAndIdComparer Instance = new();

        public bool Equals((string Provider, int EventId) x, (string Provider, int EventId) y) =>
            x.EventId == y.EventId && StringComparer.OrdinalIgnoreCase.Equals(x.Provider, y.Provider);

        public int GetHashCode((string Provider, int EventId) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Provider), obj.EventId);
    }
}
