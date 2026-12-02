using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

internal interface ISettingsService
{
    AppSettings GetSettings();

    /// <summary>
    /// Saves the SMTP, general and retention settings and applies auto-start. The saved filters stay as they are.
    /// </summary>
    /// <exception cref="Services.AutoStartException">
    /// Everything was saved, but auto-start could not be changed; the saved flag is the actual state.
    /// </exception>
    Task SaveSettingsAsync(AppSettings settings);

    /// <summary>
    /// Replaces the retention settings; nothing else changes (no auto-start registration).
    /// </summary>
    Task SaveRetentionAsync(RetentionSettings retention);

    /// <summary>
    /// Replaces the saved history filters; nothing else changes (no auto-start registration).
    /// </summary>
    Task SaveSavedFiltersAsync(IReadOnlyList<SavedFilter> filters);
    SmtpSettings GetSmtpSettings();
    GeneralSettings GetGeneralSettings();
    bool IsSmtpConfigured();

    /// <summary>
    /// The packaged application: auto-start is turned on in Windows Settings, not here.
    /// </summary>
    bool IsAutoStartManagedByWindows { get; }

    /// <summary>Opens Windows Settings > Apps > Startup.</summary>
    void OpenWindowsStartupSettings();

    /// <summary>
    /// Whether auto-start is registered. May start schtasks.exe: call it off the start-up path.
    /// </summary>
    Task<bool> IsAutoStartEnabledAsync(CancellationToken cancellationToken = default);
}
