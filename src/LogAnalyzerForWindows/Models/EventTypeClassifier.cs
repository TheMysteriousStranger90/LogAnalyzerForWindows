namespace LogAnalyzerForWindows.Models;

/// <summary>
/// Decides, during a monitoring session, which entries are muted and which are of a kind never recorded before.
/// </summary>
/// <remarks>Immutable: a changed mark produces a new instance, so it can be read from any thread.</remarks>
internal sealed class EventTypeClassifier
{
    public static readonly EventTypeClassifier Empty =
        new(new HashSet<string>(StringComparer.Ordinal), new Dictionary<string, EventTypeMark>(StringComparer.Ordinal));

    private readonly IReadOnlySet<string> _recordedBefore;
    private readonly IReadOnlyDictionary<string, EventTypeMark> _marks;

    /// <param name="recordedBefore">Kinds of events recorded before the session started.</param>
    /// <param name="marks">The user's marks by fingerprint.</param>
    public EventTypeClassifier(IReadOnlySet<string> recordedBefore, IReadOnlyDictionary<string, EventTypeMark> marks)
    {
        _recordedBefore = recordedBefore;
        _marks = marks;
    }

    public bool IsMuted(string? fingerprint) =>
        fingerprint is not null && _marks.TryGetValue(fingerprint, out var mark) && mark == EventTypeMark.Muted;

    /// <summary>Never recorded before this session and not marked (a marked kind was already looked at).</summary>
    public bool IsNew(string? fingerprint) =>
        fingerprint is not null &&
        !_recordedBefore.Contains(fingerprint) &&
        !_marks.ContainsKey(fingerprint);

    public EventTypeClassifier WithMark(string fingerprint, EventTypeMark? mark)
    {
        var marks = new Dictionary<string, EventTypeMark>(_marks, StringComparer.Ordinal);
        if (mark is { } value)
        {
            marks[fingerprint] = value;
        }
        else
        {
            marks.Remove(fingerprint);
        }

        return new EventTypeClassifier(_recordedBefore, marks);
    }
}
