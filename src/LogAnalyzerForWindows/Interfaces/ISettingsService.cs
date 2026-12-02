using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

internal interface ISettingsService
{
    AppSettings GetSettings();

    /// <summary>
    /// Saves the SMTP and general settings and applies auto-start. The saved filters stay as they are.
    /// </summary>
    Task SaveSettingsAsync(AppSettings settings);

    /// <summary>
    /// Replaces the saved history filters; nothing else changes (no auto-start registration).
    /// </summary>
    Task SaveSavedFiltersAsync(IReadOnlyList<SavedFilter> filters);
    SmtpSettings GetSmtpSettings();
    GeneralSettings GetGeneralSettings();
    bool IsSmtpConfigured();

    /// <summary>
    /// Whether the auto-start task exists. Starts schtasks.exe: call it off the start-up path.
    /// </summary>
    Task<bool> IsAutoStartEnabledAsync(CancellationToken cancellationToken = default);
}
