namespace LogAnalyzerForWindows.Database;

/// <summary>
/// Brings the local SQLite database up to the current schema before the application uses it.
/// </summary>
internal interface IDatabaseInitializer
{
    /// <summary>
    /// Applies pending EF Core migrations. Databases created by older versions with <c>EnsureCreated</c>
    /// (no migrations history) are baselined first, so their data is kept.
    /// </summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
