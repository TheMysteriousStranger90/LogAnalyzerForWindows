using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Interfaces;

internal interface ISettingsService
{
    AppSettings GetSettings();
    Task SaveSettingsAsync(AppSettings settings);
    SmtpSettings GetSmtpSettings();
    GeneralSettings GetGeneralSettings();
    bool IsSmtpConfigured();

    /// <summary>
    /// Whether the auto-start task exists. Starts schtasks.exe: call it off the start-up path.
    /// </summary>
    Task<bool> IsAutoStartEnabledAsync(CancellationToken cancellationToken = default);
}
