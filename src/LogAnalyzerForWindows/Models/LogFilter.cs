namespace LogAnalyzerForWindows.Models;

/// <summary>
/// Which stored entries a history query returns. Unset members do not filter.
/// </summary>
internal sealed record LogFilter
{
    public static readonly LogFilter None = new();

    /// <summary>One session; <see langword="null"/> for all sessions.</summary>
    public string? SessionId { get; init; }

    public string? Level { get; init; }
    public DateTime? StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public string? SearchText { get; init; }
    public int? EventId { get; init; }
    public string? Source { get; init; }

    /// <summary>One kind of event (see <see cref="EventFingerprint"/>).</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Whether kinds of events marked <see cref="EventTypeMark.Muted"/> are included.</summary>
    public bool IncludeMuted { get; init; } = true;
}
