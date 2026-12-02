using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

/// <summary>
/// Keeps the database within the retention settings. Runs one operation at a time.
/// </summary>
internal interface IDatabaseMaintenanceService
{
    /// <summary>
    /// Deletes entries older than the kept period, then the oldest entries while the database is over the size limit.
    /// After a deletion the file is compacted: always when the size limit was exceeded, otherwise at most once a day.
    /// </summary>
    /// <remarks>
    /// Only stored entries are deleted: the user's marks and the record of when each kind of event was first seen stay.
    /// </remarks>
    Task<RetentionResult> ApplyRetentionAsync(RetentionSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Rewrites the file without free space (VACUUM).</summary>
    /// <returns><see langword="false"/> when the database was busy; it is tried again later.</returns>
    Task<bool> CompactAsync(CancellationToken cancellationToken = default);

    /// <summary>The size of the database file in bytes.</summary>
    Task<long> GetDatabaseSizeAsync(CancellationToken cancellationToken = default);
}
