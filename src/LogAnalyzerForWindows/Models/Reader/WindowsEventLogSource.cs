using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Threading.Channels;
using LogAnalyzerForWindows.Models.Reader.Interfaces;

namespace LogAnalyzerForWindows.Models.Reader;

/// <summary>
/// Reads a Windows event log through the Event Log API.
/// </summary>
/// <remarks>
/// The level and the period are filtered by the event log service (XPath query), not in memory.
/// History is read first; new events then arrive through a subscription that starts at the bookmark
/// of the last read event, so nothing is missed or read twice in between.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsEventLogSource : ILogReader
{
    internal const string LevelError = "Error";
    internal const string LevelWarning = "Warning";
    internal const string LevelInformation = "Information";
    internal const string LevelAuditSuccess = "AuditSuccess";
    internal const string LevelAuditFailure = "AuditFailure";
    internal const string LevelOther = "Other";

    private const string SecurityLogName = "Security";

    // Standard event keywords (winmeta.xml): WINEVENT_KEYWORD_AUDIT_FAILURE / _AUDIT_SUCCESS.
    private const long AuditFailureKeyword = 0x10000000000000;
    private const long AuditSuccessKeyword = 0x20000000000000;

    private const int HistoryBatchSize = 200;
    private const int LiveBatchSize = 500;
    private static readonly TimeSpan LiveBatchDelay = TimeSpan.FromMilliseconds(250);

    private static readonly string[] FallbackLogNames = ["Application", SecurityLogName, "System"];

    private readonly string _logName;
    private readonly string _level;
    private readonly TimeSpan _period;
    private readonly ILogger _logger;

    public WindowsEventLogSource(string logName, string level, TimeSpan period, ILogger<WindowsEventLogSource> logger)
    {
        _logger = logger;
        ArgumentException.ThrowIfNullOrWhiteSpace(logName);
        ArgumentException.ThrowIfNullOrWhiteSpace(level);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(period, TimeSpan.Zero);

        _logName = logName;
        _level = level;
        _period = period;

        // Validates the level up front instead of failing later inside the query.
        _ = BuildLevelCondition(level);
    }

    /// <summary>
    /// Names of the classic event logs (Application, System, Security and logs created by applications).
    /// </summary>
    public static Task<List<string>> GetLogNamesAsync(ILogger logger, CancellationToken cancellationToken = default) =>
        Task.Run(() => GetLogNames(logger), cancellationToken);

    private static List<string> GetLogNames(ILogger logger)
    {
        try
        {
            var eventLogs = EventLog.GetEventLogs();
            try
            {
                var names = eventLogs
                    .Select(log => log.Log)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return names.Count > 0 ? names : [.. FallbackLogNames];
            }
            finally
            {
                foreach (var eventLog in eventLogs)
                {
                    eventLog.Dispose();
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or IOException
                                       or System.Security.SecurityException)
        {
            LogCannotListEventLogs(logger, ex);
            return [.. FallbackLogNames];
        }
    }

    /// <summary>
    /// Levels that can be monitored for a log. The Security log is made of audit events.
    /// </summary>
    public static List<string> GetLevelsForLog(string logName) =>
        string.Equals(logName, SecurityLogName, StringComparison.OrdinalIgnoreCase)
            ? [LevelAuditSuccess, LevelAuditFailure]
            : [LevelError, LevelWarning, LevelInformation];

    public async IAsyncEnumerable<IReadOnlyList<LogEntry>> ReadAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // 1. Existing events of the period, oldest first.
        var historyQuery = new EventLogQuery(_logName, PathType.LogName, BuildQuery(_level, _period));
        EventBookmark? lastBookmark = null;

        using (var reader = new EventLogReader(historyQuery))
        {
            var endOfHistory = false;
            while (!endOfHistory)
            {
                var (batch, bookmark, isEnd) = await Task.Run(() => ReadBatch(reader, HistoryBatchSize, _logger), cancellationToken)
                    .ConfigureAwait(false);

                // EventLogReader throws InvalidOperationException if ReadEvent is called again after it returned null.
                endOfHistory = isEnd;

                if (bookmark is not null)
                {
                    lastBookmark = bookmark;
                }

                if (batch.Count > 0)
                {
                    yield return batch;
                }
            }
        }

        // 2. New events. With a bookmark the subscription delivers everything written after the last read event.
        var liveQuery = new EventLogQuery(_logName, PathType.LogName, BuildQuery(_level, period: null));
        var liveEntries = Channel.CreateUnbounded<LogEntry>(new UnboundedChannelOptions { SingleReader = true });

        using var watcher = lastBookmark is null
            ? new EventLogWatcher(liveQuery)
            : new EventLogWatcher(liveQuery, lastBookmark, readExistingEvents: true);

        watcher.EventRecordWritten += (_, e) =>
        {
            if (e.EventException is not null)
            {
                LogSubscriptionError(_logger, e.EventException);
                return;
            }

            using var record = e.EventRecord;
            if (record is not null)
            {
                liveEntries.Writer.TryWrite(ToLogEntry(record, _logger));
            }
        };

        watcher.Enabled = true;
        try
        {
            while (await liveEntries.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                // Coalesce bursts into one batch: one database write and one UI update instead of one per event.
                await Task.Delay(LiveBatchDelay, cancellationToken).ConfigureAwait(false);

                var batch = new List<LogEntry>();
                while (batch.Count < LiveBatchSize && liveEntries.Reader.TryRead(out var entry))
                {
                    batch.Add(entry);
                }

                yield return batch;
            }
        }
        finally
        {
            watcher.Enabled = false;
        }
    }

    /// <summary>
    /// Every event of an exported log file (.evtx), oldest first, in batches. All levels; no live subscription.
    /// </summary>
    /// <remarks>
    /// Events from another computer often have no message resources installed here: their message is built from
    /// the event data. Throws <see cref="EventLogException"/> when the file is not a valid event log file.
    /// </remarks>
    public static async IAsyncEnumerable<IReadOnlyList<LogEntry>> ReadFileAsync(
        string path,
        int batchSize,
        ILogger logger,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);

        var query = new EventLogQuery(path, PathType.FilePath, "*");
        using var reader = await Task.Run(() => new EventLogReader(query), cancellationToken).ConfigureAwait(false);

        var isEnd = false;
        while (!isEnd)
        {
            cancellationToken.ThrowIfCancellationRequested();

            (var batch, _, isEnd) = await Task.Run(() => ReadBatch(reader, batchSize, logger), cancellationToken)
                .ConfigureAwait(false);

            if (batch.Count > 0)
            {
                yield return batch;
            }
        }
    }

    private static (List<LogEntry> Batch, EventBookmark? LastBookmark, bool IsEnd) ReadBatch(
        EventLogReader reader,
        int maxCount,
        ILogger logger)
    {
        var batch = new List<LogEntry>(maxCount);
        EventBookmark? lastBookmark = null;

        while (batch.Count < maxCount)
        {
            using var record = reader.ReadEvent();
            if (record is null)
            {
                return (batch, lastBookmark, true);
            }

            batch.Add(ToLogEntry(record, logger));
            lastBookmark = record.Bookmark;
        }

        return (batch, lastBookmark, false);
    }

    private static LogEntry ToLogEntry(EventRecord record, ILogger logger)
    {
        var xml = GetXml(record, logger);
        var fields = EventRecordMapper.ParseEventData(xml);

        // Without the provider's message resources the fields are the only readable content.
        var message = FormatMessage(record, logger) ?? EventRecordMapper.BuildFallbackMessage(fields);

        return new LogEntry
        {
            RecordId = record.RecordId,
            LogName = record.LogName,
            Timestamp = record.TimeCreated,
            Level = MapLevel(record.Level, record.Keywords),
            EventId = record.Id,
            Source = record.ProviderName,
            Message = message,
            Computer = record.MachineName,
            Xml = xml,
            EventDataJson = EventRecordMapper.ToJson(fields),
            Fingerprint = EventFingerprint.Compute(record.LogName, record.ProviderName, record.Id, message)
        };
    }

    private static string? GetXml(EventRecord record, ILogger logger)
    {
        try
        {
            return record.ToXml();
        }
        catch (EventLogException ex)
        {
            LogCannotReadEventXml(logger, record.Id, record.ProviderName, ex);
            return null;
        }
    }

    /// <summary>
    /// Maps the numeric level and the audit keywords to the level names stored in the database.
    /// Critical is reported as Error, Verbose and LogAlways as Information (as the classic event log does).
    /// </summary>
    internal static string MapLevel(byte? level, long? keywords)
    {
        if (keywords is { } k)
        {
            if ((k & AuditFailureKeyword) != 0) return LevelAuditFailure;
            if ((k & AuditSuccessKeyword) != 0) return LevelAuditSuccess;
        }

        return level switch
        {
            1 or 2 => LevelError,
            3 => LevelWarning,
            0 or 4 or 5 => LevelInformation,
            _ => LevelOther
        };
    }

    /// <summary>
    /// XPath for the event log service, e.g. <c>*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) &lt;= 3600000]]]</c>.
    /// </summary>
    internal static string BuildQuery(string level, TimeSpan? period)
    {
        var condition = $"({BuildLevelCondition(level)})";

        if (period is { } p)
        {
            var milliseconds = ((long)p.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
            condition += $" and TimeCreated[timediff(@SystemTime) <= {milliseconds}]";
        }

        return $"*[System[{condition}]]";
    }

    private static string BuildLevelCondition(string level) => level switch
    {
        LevelError => "Level=1 or Level=2",
        LevelWarning => "Level=3",
        LevelInformation => "Level=0 or Level=4 or Level=5",
        LevelAuditSuccess => $"band(Keywords,{AuditSuccessKeyword.ToString(CultureInfo.InvariantCulture)})",
        LevelAuditFailure => $"band(Keywords,{AuditFailureKeyword.ToString(CultureInfo.InvariantCulture)})",
        _ => throw new ArgumentException($"Unsupported level: '{level}'.", nameof(level))
    };

    private static string? FormatMessage(EventRecord record, ILogger logger)
    {
        try
        {
            return record.FormatDescription();
        }
        catch (EventLogException ex)
        {
            // The provider's message resources are missing (e.g. the application was uninstalled).
            LogCannotFormatEvent(logger, record.Id, record.ProviderName, ex);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot list event logs; using the default list")]
    private static partial void LogCannotListEventLogs(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Event log subscription error")]
    private static partial void LogSubscriptionError(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cannot read the XML of event {EventId} from {Provider}")]
    private static partial void LogCannotReadEventXml(ILogger logger, int eventId, string? provider, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Cannot format event {EventId} from {Provider}")]
    private static partial void LogCannotFormatEvent(ILogger logger, int eventId, string? provider, Exception exception);
}
