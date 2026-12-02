namespace LogAnalyzerForWindows.Models;

internal sealed class AppSettings
{
    public SmtpSettings Smtp { get; set; } = new();
    public GeneralSettings General { get; set; } = new();

    /// <summary>Changed only through <c>ISettingsService.SaveSavedFiltersAsync</c>.</summary>
    public IReadOnlyList<SavedFilter> SavedFilters { get; set; } = [];
}
