namespace LogAnalyzerForWindows.Models;

/// <summary>
/// An entry of a session filter list: a stored session, or <see cref="AllSessions"/> (no filter).
/// </summary>
internal sealed record SessionFilterOption(string? SessionId, string DisplayName)
{
    public static SessionFilterOption AllSessions { get; } = new(null, "All Sessions");

    public bool IsAllSessions => SessionId is null;

    public static SessionFilterOption ForSession(string sessionId) => new(sessionId, sessionId);

    public override string ToString() => DisplayName;
}
