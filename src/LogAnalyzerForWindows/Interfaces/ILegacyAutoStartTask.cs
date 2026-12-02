namespace LogAnalyzerForWindows.Interfaces;

/// <summary>
/// The Task Scheduler task that versions before 1.6 used for auto-start.
/// </summary>
internal interface ILegacyAutoStartTask
{
    Task<bool> ExistsAsync(CancellationToken cancellationToken = default);

    /// <returns>Whether the task is gone (it was removed, or never existed).</returns>
    /// <remarks>A task created with administrator rights can only be removed with administrator rights.</remarks>
    Task<bool> TryRemoveAsync(CancellationToken cancellationToken = default);
}
