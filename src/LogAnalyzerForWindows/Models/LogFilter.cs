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
    /// <summary>Words that must all appear (as word prefixes) in the message, the source or the event data.</summary>
    public string? SearchText { get; init; }
    public int? EventId { get; init; }
    public string? Source { get; init; }

    /// <summary>
    /// An EventData field that must equal <see cref="FieldValue"/> (case-insensitive for ASCII letters),
    /// e.g. TargetUserName = admin.
    /// </summary>
    public string? FieldName { get; init; }

    public string? FieldValue { get; init; }

    /// <summary>One kind of event (see <see cref="EventFingerprint"/>).</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Whether kinds of events marked <see cref="EventTypeMark.Muted"/> are included.</summary>
    public bool IncludeMuted { get; init; } = true;
}
