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
    /// <returns><see langword="true"/> when the database was created now (a new installation).</returns>
    Task<bool> InitializeAsync(CancellationToken cancellationToken = default);
}
