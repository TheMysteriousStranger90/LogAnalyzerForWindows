namespace LogAnalyzerForWindows.Interfaces;

/// <summary>
/// Administrator rights on demand: the application starts with the user's rights and restarts elevated
/// only when the user asks for it (needed for the Security log).
/// </summary>
internal interface IElevationService
{
    /// <summary>
    /// Gets a value indicating whether the current process runs with administrator rights.
    /// </summary>
    bool IsElevated { get; }

    /// <summary>
    /// Raised after an elevated instance was started; the current instance should shut down.
    /// </summary>
    event EventHandler? ElevatedInstanceStarted;

    /// <summary>
    /// Starts an elevated instance through the UAC prompt.
    /// </summary>
    /// <returns><see langword="false"/> when the user cancelled the UAC prompt or the restart failed.</returns>
    bool TryRestartElevated();
}
