using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

internal interface IEvtxImportService
{
    /// <summary>
    /// Stores every event of an exported event log file (.evtx) in a new session.
    /// </summary>
    /// <param name="progress">Receives the number of events imported so far.</param>
    /// <remarks>
    /// A cancelled or failed import deletes what it had stored. Throws
    /// <see cref="System.Diagnostics.Eventing.Reader.EventLogException"/> for a file that is not a valid event log.
    /// </remarks>
    Task<EvtxImportResult> ImportAsync(string path, IProgress<int>? progress, CancellationToken cancellationToken = default);
}
