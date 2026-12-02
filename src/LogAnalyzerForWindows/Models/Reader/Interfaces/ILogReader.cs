namespace LogAnalyzerForWindows.Models.Reader.Interfaces;

/// <summary>
/// A source of log entries: first the existing entries of the requested period, then new entries as they are written.
/// </summary>
internal interface ILogReader
{
    /// <summary>
    /// Streams batches of entries until <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">The log cannot be read with the current rights.</exception>
    IAsyncEnumerable<IReadOnlyList<LogEntry>> ReadAsync(CancellationToken cancellationToken);
}
