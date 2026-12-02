using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Models.Reader;
using LogAnalyzerForWindows.ViewModels.Messages;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// Real-time monitoring: log/level/period selection, the output list, saving entries to the database and exporting them.
/// </summary>
/// <remarks>
/// Commands and properties are used from the UI thread. Monitor events arrive on thread-pool threads
/// and reach the UI state only through <see cref="IUiDispatcher"/>.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class MonitoringViewModel : ObservableObject, IDisposable,
    IRecipient<EventTypeMarkChangedMessage>
{
    private const string SecurityLogName = "Security";
    private const string DefaultLogName = "System";
    private const int MaxOutputLines = 5000;
    private const int OutputBatchSize = 200;
    private const string NewEventTypePrefix = "[NEW] ";

    private readonly ILogMonitor _monitor;
    private readonly ILogRepository _logRepository;
    private readonly ILogStatisticsService _statisticsService;
    private readonly ILogExportService _exportService;
    private readonly IElevationService _elevationService;
    private readonly IUiDispatcher _dispatcher;
    private readonly IMessenger _messenger;
    private readonly StatusViewModel _status;
    private readonly ILoggerFactory _loggerFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    // Record ids seen in the current session: the subscription and the history read can overlap.
    private readonly ConcurrentDictionary<long, byte> _seenRecordIds = new();

    // Database writes of the monitor run one after another, in the order the batches arrived.
    private readonly Lock _saveChainLock = new();
    private Task _saveChain = Task.CompletedTask;

    // Processing of received batches (classification and output); awaited together with the saves.
    private readonly Lock _processingLock = new();
    private Task _processing = Task.CompletedTask;

    // Which entries are muted or new. Replaced (never mutated) when the session starts or a mark changes.
    private Task<EventTypeClassifier> _classifier = Task.FromResult(EventTypeClassifier.Empty);

    // Session counters for the status line (UI thread).
    private readonly HashSet<string> _newEventTypes = new(StringComparer.Ordinal);
    private int _mutedCount;

    private EventHandler<LogsChangedEventArgs>? _onLogsChangedHandler;
    private CancellationTokenSource? _processingCts;
    private string? _currentSessionId;
    private string? _lastMonitoringError;
    private bool _disposed;

    public MonitoringViewModel(
        ILogMonitor monitor,
        ILogRepository logRepository,
        ILogStatisticsService statisticsService,
        ILogExportService exportService,
        IElevationService elevationService,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        StatusViewModel status,
        ILoggerFactory loggerFactory,
        TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<MonitoringViewModel>();
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _logRepository = logRepository ?? throw new ArgumentNullException(nameof(logRepository));
        _statisticsService = statisticsService ?? throw new ArgumentNullException(nameof(statisticsService));
        _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        _elevationService = elevationService ?? throw new ArgumentNullException(nameof(elevationService));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));
        _status = status ?? throw new ArgumentNullException(nameof(status));

        _monitor.MonitoringStarted += OnMonitoringStateChanged;
        _monitor.MonitoringStopped += OnMonitoringStateChanged;
        _monitor.MonitoringFailed += OnMonitoringFailed;
        _messenger.RegisterAll(this);

        SelectedPeriod = Periods[0];
    }

    public RangeObservableCollection<string> LogSources { get; } = [];
    public RangeObservableCollection<string> LogLevels { get; } = [];
    public IReadOnlyList<MonitoringPeriod> Periods { get; } = MonitoringPeriod.All;

    /// <summary>
    /// Real-time output, newest last. Capped at <see cref="MaxOutputLines"/>; every entry is still saved to the database.
    /// </summary>
    public RangeObservableCollection<string> OutputLines { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string? SelectedLogSource { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string? SelectedLogLevel { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial MonitoringPeriod? SelectedPeriod { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    public partial bool IsMonitoring { get; private set; }

    /// <summary>
    /// Set by the main window: monitoring is unavailable while the database view is shown.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    public partial bool IsDatabaseModeActive { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveLogsCommand))]
    public partial int UniqueLogCount { get; private set; }

    partial void OnSelectedLogSourceChanged(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        var previousLevel = SelectedLogLevel;

        LogLevels.ReplaceAll(WindowsEventLogSource.GetLevelsForLog(value));

        SelectedLogLevel = previousLevel is not null && LogLevels.Contains(previousLevel)
            ? previousLevel
            : LogLevels[0];
    }

    public async Task LoadLogSourcesAsync()
    {
        var sources = await WindowsEventLogSource.GetLogNamesAsync(_logger);

        LogSources.ReplaceAll(sources);

        SelectedLogSource = LogSources.Contains(DefaultLogName) ? DefaultLogName : LogSources.FirstOrDefault();
    }

    private bool CanStart() =>
        !IsDatabaseModeActive &&
        !IsMonitoring &&
        !string.IsNullOrEmpty(SelectedLogSource) &&
        !string.IsNullOrEmpty(SelectedLogLevel) &&
        SelectedPeriod is not null;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        if (!CanStart() || SelectedLogSource is not { } logSource || SelectedLogLevel is not { } logLevel ||
            SelectedPeriod is not { } period)
        {
            return;
        }

        if (!_elevationService.IsElevated && string.Equals(logSource, SecurityLogName, StringComparison.OrdinalIgnoreCase))
        {
            _status.Message = "Reading the Security log requires administrator rights. Use 'Restart as Administrator'.";
            return;
        }

        _status.IsBusy = true;
        _status.Message = "Starting monitoring...";
        OutputLines.Clear();
        _seenRecordIds.Clear();
        UniqueLogCount = 0;
        _lastMonitoringError = null;
        _newEventTypes.Clear();
        _mutedCount = 0;

        // "New" means not recorded before this session: the snapshot must be taken before the first batch is saved.
        var classifier = LoadClassifierAsync();
        Volatile.Write(ref _classifier, classifier);
        lock (_saveChainLock)
        {
            _saveChain = WhenBothAsync(_saveChain, classifier);
        }

        _processingCts?.Cancel();
        _processingCts?.Dispose();
        _processingCts = new CancellationTokenSource();
        var processingToken = _processingCts.Token;

        // Captured per session: a late batch of a stopped session must not use the next session's settings.
        var sessionId = $"Session_{_timeProvider.GetUtcNow():yyyyMMdd_HHmmss}_{logSource}";
        _currentSessionId = sessionId;

        // The level and the period are filtered by the event log service.
        var reader = new WindowsEventLogSource(
            logSource,
            logLevel,
            period.Duration,
            _loggerFactory.CreateLogger<WindowsEventLogSource>());

        _onLogsChangedHandler = (_, args) =>
            TrackProcessing(ProcessNewLogsAsync(args.Logs, logSource, logLevel, sessionId, processingToken));

        _monitor.LogsChanged += _onLogsChangedHandler;
        _monitor.Monitor(reader);
    }

    private bool CanStop() => !IsDatabaseModeActive && IsMonitoring;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        _status.Message = "Stopping monitoring...";
        StopCore();
    }

    private void StopCore()
    {
        _processingCts?.Cancel();
        _monitor.StopMonitoring();

        if (_onLogsChangedHandler is not null)
        {
            _monitor.LogsChanged -= _onLogsChangedHandler;
            _onLogsChangedHandler = null;
        }
    }

    /// <summary>
    /// Stops monitoring before the application restarts (e.g. elevated).
    /// </summary>
    public void StopIfRunning()
    {
        if (IsMonitoring)
        {
            StopCore();
        }
    }

    private bool CanSaveLogs() => UniqueLogCount > 0;

    /// <summary>
    /// Exports the current (or last) monitoring session. The parameter is the export format (TXT, JSON).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveLogs))]
    private async Task SaveLogsAsync(string? format)
    {
        if (string.IsNullOrEmpty(format) || _currentSessionId is not { } sessionId)
        {
            _status.Message = "No logs to save or format not selected.";
            return;
        }

        _status.Message = "Saving logs...";
        _status.IsBusy = true;

        try
        {
            // Every monitored entry is in the database: export the session from there instead of keeping it in memory.
            await WaitForPendingWorkAsync();
            var sessionLogs = await _logRepository.GetSessionLogsAsync(sessionId);

            var filePath = await _exportService.ExportLogsAsync(sessionLogs, format);
            _status.Message = $"Logs saved to: {filePath}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or DbException)
        {
            LogExportFailed(_logger, ex);
            _status.Message = $"Error saving logs: {ex.Message}";
        }
        finally
        {
            _status.IsBusy = false;
        }
    }

    /// <summary>
    /// Runs on a thread-pool thread (raised by the log monitor). UI state is only touched through the dispatcher.
    /// </summary>
    private async Task ProcessNewLogsAsync(
        IReadOnlyList<LogEntry> logs,
        string logSource,
        string logLevel,
        string sessionId,
        CancellationToken cancellationToken)
    {
        try
        {
            if (cancellationToken.IsCancellationRequested) return;

            // Entries without a record id cannot be matched against earlier reads, so they are kept.
            var newLogs = logs
                .Where(log => log.RecordId is not { } id || _seenRecordIds.TryAdd(id, 0))
                .ToList();

            if (newLogs.Count == 0) return;

            EnqueueSaveToDatabase(newLogs, sessionId);

            var classifier = await Volatile.Read(ref _classifier);

            foreach (var batch in newLogs.Chunk(OutputBatchSize))
            {
                if (cancellationToken.IsCancellationRequested) return;

                await _dispatcher.InvokeAsync(
                    () => AppendToOutput(batch, classifier, logSource, logLevel, sessionId),
                    cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fire-and-forget boundary: an exception here would otherwise be unobserved.
            LogProcessingFailed(_logger, ex);
        }
    }

    private void AppendToOutput(
        LogEntry[] batch,
        EventTypeClassifier classifier,
        string logSource,
        string logLevel,
        string sessionId)
    {
        var lines = new List<string>(batch.Length);
        foreach (var log in batch)
        {
            // Muted entries are stored, only not shown.
            if (classifier.IsMuted(log.Fingerprint))
            {
                _mutedCount++;
                continue;
            }

            if (classifier.IsNew(log.Fingerprint))
            {
                _newEventTypes.Add(log.Fingerprint!);
                lines.Add(NewEventTypePrefix + log);
            }
            else
            {
                lines.Add(log.ToString());
            }
        }

        OutputLines.AddRange(lines);

        var overflow = OutputLines.Count - MaxOutputLines;
        if (overflow > 0)
        {
            OutputLines.RemoveRange(0, overflow);
        }

        UniqueLogCount += batch.Length;

        var shownNote = OutputLines.Count >= MaxOutputLines ? $", showing last {MaxOutputLines}" : string.Empty;
        var newNote = _newEventTypes.Count > 0 ? $", new kinds: {_newEventTypes.Count}" : string.Empty;
        var mutedNote = _mutedCount > 0 ? $", muted: {_mutedCount}" : string.Empty;
        _status.Message =
            $"Monitoring {logSource}... Unique '{logLevel}' logs found: {UniqueLogCount}{shownNote}{newNote}{mutedNote} " +
            $"(Session: {sessionId})";
    }

    private void EnqueueSaveToDatabase(List<LogEntry> logs, string sessionId)
    {
        lock (_saveChainLock)
        {
            _saveChain = SaveAfterAsync(_saveChain, logs, sessionId);
        }
    }

    private async Task SaveAfterAsync(Task previousSave, List<LogEntry> logs, string sessionId)
    {
        await previousSave;
        await SaveLogsToDatabaseAsync(logs, sessionId);
    }

    private static async Task WhenBothAsync(Task first, Task second)
    {
        await first;
        await second;
    }

    private void TrackProcessing(Task processing)
    {
        // Cancelled processing (monitoring stopped) must not fail the waiters.
        var settled = processing.ContinueWith(static _ => { }, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        lock (_processingLock)
        {
            _processing = WhenBothAsync(_processing, settled);
        }
    }

    /// <summary>
    /// Completes when every batch received so far has been shown and written to the database.
    /// </summary>
    internal async Task WaitForPendingWorkAsync()
    {
        Task processing;
        lock (_processingLock)
        {
            processing = _processing;
        }

        // Processing enqueues the saves, so the save chain is read after it completed.
        await processing;

        Task saves;
        lock (_saveChainLock)
        {
            saves = _saveChain;
        }

        await saves;
    }

    private async Task<EventTypeClassifier> LoadClassifierAsync()
    {
        try
        {
            var marks = await _logRepository.GetEventTypeMarksAsync();
            var recorded = await _logRepository.GetRecordedFingerprintsAsync();
            return new EventTypeClassifier(recorded, marks);
        }
        catch (Exception ex) when (ex is InvalidOperationException or DbException or IOException)
        {
            // Monitoring still works; entries are just not marked as new or muted.
            LogClassifierLoadFailed(_logger, ex);
            return EventTypeClassifier.Empty;
        }
    }

    public void Receive(EventTypeMarkChangedMessage message)
    {
        var current = Volatile.Read(ref _classifier);
        Volatile.Write(ref _classifier, WithMarkAsync(current, message.Fingerprint, message.Mark));
    }

    private static async Task<EventTypeClassifier> WithMarkAsync(
        Task<EventTypeClassifier> classifier,
        string fingerprint,
        EventTypeMark? mark) =>
        (await classifier).WithMark(fingerprint, mark);

    private async Task SaveLogsToDatabaseAsync(List<LogEntry> logs, string sessionId)
    {
        try
        {
            await _logRepository.SaveLogsAsync(logs, sessionId);
            await _statisticsService.InvalidateCacheAsync(sessionId);

            // Messages are delivered on the UI thread.
            _dispatcher.Post(() => _messenger.Send(new LogsSavedMessage(sessionId)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or DbException or IOException)
        {
            LogDatabaseSaveFailed(_logger, logs.Count, sessionId, ex);
        }
    }

    private void OnMonitoringFailed(object? sender, MonitoringFailedEventArgs e)
    {
        _dispatcher.Post(() => _lastMonitoringError = e.Message);
    }

    private void OnMonitoringStateChanged(object? sender, EventArgs e)
    {
        _dispatcher.Post(() =>
        {
            IsMonitoring = _monitor.IsMonitoring;
            _status.IsBusy = false;

            if (IsMonitoring)
            {
                _status.Message = "Monitoring started.";
            }
            else
            {
                _status.Message = _lastMonitoringError is null
                    ? "Monitoring stopped."
                    : $"Monitoring stopped: {_lastMonitoringError}";
            }

            _messenger.Send(new MonitoringStateChangedMessage(IsMonitoring));
        });
    }

    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        StopIfRunning();

        _monitor.MonitoringStarted -= OnMonitoringStateChanged;
        _monitor.MonitoringStopped -= OnMonitoringStateChanged;
        _monitor.MonitoringFailed -= OnMonitoringFailed;
        _messenger.UnregisterAll(this);

        _processingCts?.Cancel();
        _processingCts?.Dispose();
        _processingCts = null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Exporting the monitoring session failed")]
    private static partial void LogExportFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading the marks of event kinds failed; entries are not classified")]
    private static partial void LogClassifierLoadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Processing monitored entries failed")]
    private static partial void LogProcessingFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Saving {Count} entries of session {SessionId} to the database failed")]
    private static partial void LogDatabaseSaveFailed(ILogger logger, int count, string sessionId, Exception exception);
}
