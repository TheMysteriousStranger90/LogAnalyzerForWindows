namespace LogAnalyzerForWindows.Interfaces;

/// <summary>
/// Starting the application on Windows logon.
/// </summary>
internal interface IAutoStartTask
{
    /// <summary>
    /// Whether auto-start is registered. May start an external process: call it off the start-up path.
    /// </summary>
    Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers or removes auto-start.
    /// </summary>
    /// <exception cref="InvalidOperationException">The registration could not be changed.</exception>
    Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);
}
