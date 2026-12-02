namespace LogAnalyzerForWindows.Models;

/// <summary>
/// How much history the database keeps. Zero means no limit.
/// </summary>
/// <remarks>
/// Chosen once, at the first start with retention support (<see cref="ForFirstRun"/>): a new installation gets the
/// default limits, an existing history is kept in full until the user sets limits.
/// </remarks>
internal sealed class RetentionSettings
{
    public const int DefaultKeepDays = 30;
    public const int DefaultMaxDatabaseSizeMb = 500;

    /// <summary>Entries with an older event time are deleted.</summary>
    public int KeepDays { get; set; } = DefaultKeepDays;

    /// <summary>Above this size the oldest entries are deleted.</summary>
    public int MaxDatabaseSizeMb { get; set; } = DefaultMaxDatabaseSizeMb;

    /// <summary>No limits: nothing is deleted automatically.</summary>
    public static RetentionSettings KeepEverything() => new() { KeepDays = 0, MaxDatabaseSizeMb = 0 };

    /// <summary>
    /// The default limits for a new database; for a database with history, no limits, so an update never deletes
    /// history the user did not choose to delete.
    /// </summary>
    public static RetentionSettings ForFirstRun(bool isNewDatabase) => isNewDatabase ? new() : KeepEverything();
}
