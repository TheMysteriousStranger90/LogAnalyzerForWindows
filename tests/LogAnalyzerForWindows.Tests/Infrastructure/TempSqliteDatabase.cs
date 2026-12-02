using LogAnalyzerForWindows.Database;
using LogAnalyzerForWindows.Database.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// A real SQLite database file (the production provider) in a temporary folder.
/// </summary>
internal sealed class TempSqliteDatabase : IDisposable
{
    private readonly TempDirectory _directory = new();

    private TempSqliteDatabase()
    {
        FilePath = _directory.Combine("logs.db");
        ConnectionString = new SqliteConnectionStringBuilder { DataSource = FilePath }.ToString();

        var options = new DbContextOptionsBuilder<LogAnalyzerDbContext>()
            .UseSqlite(ConnectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .Options;

        Factory = new PooledDbContextFactory<LogAnalyzerDbContext>(options);
    }

    public string FilePath { get; }

    public string ConnectionString { get; }

    public IDbContextFactory<LogAnalyzerDbContext> Factory { get; }

    /// <summary>
    /// An empty file: no tables yet.
    /// </summary>
    public static TempSqliteDatabase CreateEmpty() => new();

    /// <summary>
    /// A database with the current schema, created the way the application does it on start.
    /// </summary>
    public static async Task<TempSqliteDatabase> CreateMigratedAsync()
    {
        var database = new TempSqliteDatabase();
        await database.CreateInitializer().InitializeAsync(TestContext.Current.CancellationToken);
        return database;
    }

    public DatabaseInitializer CreateInitializer() => new(Factory, NullLogger<DatabaseInitializer>.Instance);

    public LogRepository CreateRepository(TimeProvider? timeProvider = null) =>
        new(Factory, timeProvider ?? new FakeTimeProvider());

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    public async Task<List<string>> QueryStringsAsync(string sql)
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    public void Dispose()
    {
        // Pooled connections keep the file open.
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }
}
