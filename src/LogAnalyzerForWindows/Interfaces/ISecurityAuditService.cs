using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

internal interface ISecurityAuditService
{
    /// <summary>
    /// Reads failed logons, remote desktop logons, special privilege assignments and account changes.
    /// </summary>
    /// <param name="filePath">An exported Security log (.evtx); <see langword="null"/> for this computer's Security log.</param>
    /// <param name="period">How far back; <see langword="null"/> for every event.</param>
    /// <remarks>
    /// This computer's Security log needs administrator rights (<see cref="UnauthorizedAccessException"/> otherwise).
    /// A file that is not an event log throws <see cref="System.Diagnostics.Eventing.Reader.EventLogException"/>.
    /// </remarks>
    Task<SecurityAuditResult> ReadAsync(string? filePath, TimeSpan? period, CancellationToken cancellationToken = default);
}
