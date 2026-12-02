namespace LogAnalyzerForWindows.Interfaces;

/// <summary>
/// Starting the application on Windows logon.
/// </summary>
internal interface IAutoStartTask
{
    /// <summary>
    /// The packaged (Store, MSIX) application: auto-start is a startup task the user turns on in Windows Settings,
    /// not something the application can change.
    /// </summary>
    bool IsManagedByWindows { get; }

    /// <summary>
    /// Whether auto-start is registered. May start an external process: call it off the start-up path.
    /// </summary>
    Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers or removes auto-start. Does nothing when <see cref="IsManagedByWindows"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The registration could not be changed.</exception>
    Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default);

    /// <summary>Opens Windows Settings > Apps > Startup.</summary>
    void OpenWindowsStartupSettings();
}
