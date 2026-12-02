namespace LogAnalyzerForWindows.Models;

/// <param name="SessionId">The session the entries were stored in.</param>
/// <param name="Count">The number of imported events (0: the file had none, and no session was created).</param>
internal sealed record EvtxImportResult(string SessionId, int Count);
