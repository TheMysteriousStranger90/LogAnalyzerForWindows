using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Models.Reader;

namespace LogAnalyzerForWindows.Services;

/// <inheritdoc cref="IEvtxImportService"/>
[SupportedOSPlatform("windows")]
internal sealed partial class EvtxImportService(
    ILogRepository repository,
    ILogStatisticsService statisticsService,
    TimeProvider timeProvider,
    ILogger<EvtxImportService> logger) : IEvtxImportService
{
    internal const int DefaultBatchSize = 1000;
    private const int MaxFileNameLength = 40;

    /// <summary>Events read and stored per database transaction.</summary>
    internal int BatchSize { get; init; } = DefaultBatchSize;

    public async Task<EvtxImportResult> ImportAsync(
        string path,
        IProgress<int>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var sessionId = CreateSessionId(path);
        var count = 0;
        var completed = false;

        try
        {
            var batches = WindowsEventLogSource.ReadFileAsync(path, BatchSize, logger, cancellationToken);
            await foreach (var batch in batches.ConfigureAwait(false))
            {
                await repository.SaveImportedLogsAsync(batch, sessionId, cancellationToken).ConfigureAwait(false);
                count += batch.Count;
                progress?.Report(count);
            }

            completed = true;
        }
        finally
        {
            if (!completed && count > 0)
            {
                // Cancelled or failed half-way: a partial session would look like the whole file.
                await repository.DeleteSessionAsync(sessionId).ConfigureAwait(false);
                LogPartialImportRemoved(logger, count);
            }
        }

        if (count > 0)
        {
            await statisticsService.InvalidateCacheAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }

        LogImported(logger, count, sessionId);
        return new EvtxImportResult(sessionId, count);
    }

    /// <summary>
    /// <c>Import_&lt;file name&gt;_&lt;UTC time&gt;</c>, with only letters, digits, '-' and '_' from the file name.
    /// </summary>
    internal string CreateSessionId(string path)
    {
        var name = new string(Path.GetFileNameWithoutExtension(path)
            .Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')
            .Take(MaxFileNameLength)
            .ToArray());

        if (name.Length == 0)
        {
            name = "File";
        }

        return $"Import_{name}_{timeProvider.GetUtcNow():yyyyMMdd_HHmmss}";
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Imported {Count} events into session {SessionId}")]
    private static partial void LogImported(ILogger logger, int count, string sessionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Import did not complete; removed the {Count} events stored so far")]
    private static partial void LogPartialImportRemoved(ILogger logger, int count);
}
