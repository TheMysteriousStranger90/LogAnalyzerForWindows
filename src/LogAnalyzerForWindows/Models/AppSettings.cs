namespace LogAnalyzerForWindows.Models;

internal sealed class AppSettings
{
    public SmtpSettings Smtp { get; set; } = new();
    public GeneralSettings General { get; set; } = new();

    /// <summary>
    /// <see langword="null"/> until chosen (see <see cref="RetentionSettings.ForFirstRun"/>); treated as no limits.
    /// </summary>
    public RetentionSettings? Retention { get; set; }

    /// <summary>Changed only through <c>ISettingsService.SaveSavedFiltersAsync</c>.</summary>
    public IReadOnlyList<SavedFilter> SavedFilters { get; set; } = [];
}
