using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Mail;
using System.Runtime.Versioning;
using System.Windows.Input;
using Avalonia.Collections;
using Avalonia.Threading;
using LogAnalyzerForWindows.Commands;
using LogAnalyzerForWindows.Database;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Models.Reader;

namespace LogAnalyzerForWindows.ViewModels;

internal sealed class MainWindowViewModel : ViewModelBase, IAsyncDisposable, IDisposable
{
    private readonly IEmailService _emailService;
    private readonly IDialogService _dialogService;
    private readonly ILogExportService _exportService;
    private readonly IFileSystemService _fileSystemService;
    private readonly ILogMonitor _monitor;
    private readonly ILogRepository _logRepository;
    private readonly ILogStatisticsService _statisticsService;
    private readonly IDatabaseInitializer _databaseInitializer;
    private readonly IElevationService _elevationService;
    private readonly FileSystemWatcher _folderWatcher;
    private readonly Func<ILogRepository, PaginationViewModel> _paginationViewModelFactory;

    private string _selectedLogLevel = string.Empty;
    private string _selectedLogSource = string.Empty;
    private string _selectedTime = string.Empty;
    private ICommand? _sendEmailCommand;
    private EventHandler<LogsChangedEventArgs>? _onLogsChangedHandler;

    private const int MaxOutputLines = 5000;
    private const int OutputBatchSize = 200;

    // Record ids seen in the current session: the subscription and the history read can overlap.
    private readonly ConcurrentDictionary<long, byte> _seenRecordIds = new();

    // Database writes of the monitor run one after another, in the order the batches arrived.
    private readonly Lock _saveChainLock = new();
    private Task _saveChain = Task.CompletedTask;
    private string? _lastMonitoringError;
    private CancellationTokenSource? _processingCts;
    private int _uniqueLogCount;

    private DashboardViewModel? _dashboardViewModel;
    private string _textBlock = string.Empty;
    private string _selectedFormat = "TXT";
    private bool _isLoading;
    private bool _canSave;
    private string _userEmail = string.Empty;
    private string _currentSessionId = string.Empty;
    private PaginationViewModel? _paginationViewModel;
    private bool _useDatabaseMode;
    private AvaloniaList<string> _availableSessions = new();
    private string? _selectedSession;
    private bool _hasDatabaseRecords;

    public bool IsMonitoring => _monitor.IsMonitoring;

    public DashboardViewModel? DashboardViewModel
    {
        get => _dashboardViewModel;
        private set => SetProperty(ref _dashboardViewModel, value);
    }

    public AvaloniaList<string> LogSources { get; } = new();
    public AvaloniaList<string> LogLevels { get; private set; } = new();
    public AvaloniaList<string> Times { get; } = ["Last hour", "Last 24 hours", "Last 3 days", "Last 7 days"];
    public AvaloniaList<string> Formats { get; } = ["TXT", "JSON"];

    public string TextBlock
    {
        get => _textBlock;
        set => SetProperty(ref _textBlock, value);
    }

    /// <summary>
    /// Real-time monitoring output, newest last. Capped at <see cref="MaxOutputLines"/> so a long session
    /// does not grow the UI without bound; every entry is still saved to the database and kept for export.
    /// </summary>
    public AvaloniaList<string> OutputLines { get; } = [];

    public string SelectedLogSource
    {
        get => _selectedLogSource;
        set
        {
            if (SetProperty(ref _selectedLogSource, value))
            {
                LoadAvailableLevelsForSource();
                (StartCommand as RelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    public string SelectedLogLevel
    {
        get => _selectedLogLevel;
        set
        {
            if (SetProperty(ref _selectedLogLevel, value))
            {
                (StartCommand as RelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    public string SelectedTime
    {
        get => _selectedTime;
        set
        {
            if (SetProperty(ref _selectedTime, value))
            {
                (StartCommand as RelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    public string SelectedFormat
    {
        get => _selectedFormat;
        set
        {
            if (SetProperty(ref _selectedFormat, value))
            {
                UpdateCanSaveState();
                (ExportSessionCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    public bool CanSave
    {
        get => _canSave;
        private set => SetProperty(ref _canSave, value);
    }

    public string UserEmail
    {
        get => _userEmail;
        set
        {
            if (SetProperty(ref _userEmail, value))
            {
                (_sendEmailCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    private static string DefaultLogFolderPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AzioEventLogAnalyzer");

    public static bool IsFolderExists => Directory.Exists(DefaultLogFolderPath);

    public ICommand StartCommand { get; }
    public ICommand StopCommand { get; }

    private readonly ISettingsService _settingsService;
    public ICommand OpenSettingsCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand ArchiveLatestFolderCommand { get; }
    public ICommand ExportSessionCommand { get; }
    public ICommand DeleteSessionCommand { get; }
    public ICommand RestartAsAdministratorCommand { get; }

    /// <summary>
    /// Gets a value indicating whether the application runs with administrator rights (required for the Security log).
    /// </summary>
    public bool IsElevated => _elevationService.IsElevated;

    public ICommand SendEmailCommand => _sendEmailCommand ??= new AsyncRelayCommand(
        SendEmailAsync,
        CanSendEmail
    );

    public PaginationViewModel? PaginationViewModel
    {
        get => _paginationViewModel;
        private set => SetProperty(ref _paginationViewModel, value);
    }

    public AvaloniaList<string> AvailableSessions
    {
        get => _availableSessions;
        private set => SetProperty(ref _availableSessions, value);
    }

    public string? SelectedSession
    {
        get => _selectedSession;
        set
        {
            if (SetProperty(ref _selectedSession, value))
            {
                ApplySessionFilter();
                (ExportSessionCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
                (DeleteSessionCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    public bool HasDatabaseRecords
    {
        get => _hasDatabaseRecords;
        private set
        {
            if (SetProperty(ref _hasDatabaseRecords, value))
            {
                (ClearHistoryCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    public ICommand ViewHistoryCommand { get; }
    public ICommand ClearHistoryCommand { get; }

    public bool UseDatabaseMode
    {
        get => _useDatabaseMode;
        set
        {
            if (SetProperty(ref _useDatabaseMode, value))
            {
                if (value)
                {
                    InitializeDatabaseMode();
                }
                else
                {
                    PaginationViewModel = null;
                }

                (StartCommand as RelayCommand)?.OnCanExecuteChanged();
                (StopCommand as RelayCommand)?.OnCanExecuteChanged();
                (ClearHistoryCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
            }
        }
    }

    public bool CanToggleDatabaseMode => !_monitor.IsMonitoring;

    public MainWindowViewModel(
        IEmailService emailService,
        IFileSystemService fileSystemService,
        ILogMonitor monitor,
        ILogRepository logRepository,
        ISettingsService settingsService,
        IDialogService dialogService,
        ILogStatisticsService statisticsService,
        ILogExportService exportService,
        IDatabaseInitializer databaseInitializer,
        IElevationService elevationService,
        Func<ILogRepository, PaginationViewModel> paginationViewModelFactory)
    {
        _databaseInitializer = databaseInitializer ?? throw new ArgumentNullException(nameof(databaseInitializer));
        _elevationService = elevationService ?? throw new ArgumentNullException(nameof(elevationService));
        _emailService = emailService ?? throw new ArgumentNullException(nameof(emailService));
        _fileSystemService = fileSystemService ?? throw new ArgumentNullException(nameof(fileSystemService));
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _logRepository = logRepository ?? throw new ArgumentNullException(nameof(logRepository));
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _exportService = exportService ?? throw new ArgumentNullException(nameof(exportService));
        _statisticsService = statisticsService ?? throw new ArgumentNullException(nameof(statisticsService));
        _paginationViewModelFactory = paginationViewModelFactory ??
                                      throw new ArgumentNullException(nameof(paginationViewModelFactory));

        _monitor.MonitoringStarted += OnMonitoringStateChanged;
        _monitor.MonitoringStopped += OnMonitoringStateChanged;
        _monitor.MonitoringFailed += OnMonitoringFailed;

        OpenSettingsCommand = new AsyncRelayCommand(OpenSettingsAsync);
        StartCommand = new RelayCommand(StartMonitoring, CanStartMonitoring);
        StopCommand = new RelayCommand(StopMonitoring, CanStopMonitoring);
        SaveCommand = new AsyncRelayCommand(SaveLogsAsync, () => CanSave);
        OpenFolderCommand = new RelayCommand(OpenLogFolder, () => IsFolderExists);
        ArchiveLatestFolderCommand = new AsyncRelayCommand(ArchiveLogFolderAsync, () => IsFolderExists);
        ExportSessionCommand = new AsyncRelayCommand(ExportSessionLogsAsync, CanExportSession);
        DeleteSessionCommand = new AsyncRelayCommand(DeleteSessionAsync, CanDeleteSession);
        RestartAsAdministratorCommand = new RelayCommand(RestartAsAdministrator, () => !IsElevated);
        ViewHistoryCommand = new AsyncRelayCommand(ViewHistoryAsync);
        ClearHistoryCommand = new AsyncRelayCommand(ClearOldHistoryAsync, CanClearHistory);

        Directory.CreateDirectory(DefaultLogFolderPath);

        // Only the application's own folder (date folders and archives), not the whole Documents tree.
        _folderWatcher = new FileSystemWatcher(DefaultLogFolderPath)
        {
            NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,
            IncludeSubdirectories = true
        };

        _folderWatcher.Created += OnLogDirectoryChanged;
        _folderWatcher.Deleted += OnLogDirectoryChanged;
        _folderWatcher.Renamed += OnLogDirectoryChanged;

        try
        {
            _folderWatcher.EnableRaisingEvents = true;
        }
        catch (PlatformNotSupportedException ex)
        {
            Debug.WriteLine($"FileSystemWatcher not supported on this platform: {ex.Message}");
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"Failed to enable FileSystemWatcher: {ex.Message}");
        }

        OnPropertyChanged(nameof(IsFolderExists));
        UpdateCanSaveState();

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            await InitializeDatabaseAsync();
            await CheckDatabaseRecordsAsync();
            await LoadAvailableLogSourcesAsync();

            DashboardViewModel = new DashboardViewModel(_statisticsService);
            await DashboardViewModel.LoadSessionsAsync();
            await DashboardViewModel.LoadDashboardDataAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Initialization error: {ex.Message}");
        }
    }

    private bool CanSendEmail()
    {
        if (!IsValidEmail(UserEmail)) return false;
        try
        {
            return Directory.Exists(DefaultLogFolderPath) &&
                   Directory.GetFiles(DefaultLogFolderPath, "*.zip").Length != 0;
        }
        catch (UnauthorizedAccessException ex)
        {
            Debug.WriteLine($"Access denied checking for zip files: {ex.Message}");
            return false;
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"IO error checking for zip files: {ex.Message}");
            return false;
        }
    }

    private static bool IsValidEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            return false;

        try
        {
            var addr = new MailAddress(email);
            return addr.Address == email;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private async Task LoadAvailableLogSourcesAsync()
    {
        try
        {
            var sources = await WindowsEventLogSource.GetLogNamesAsync();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                LogSources.Clear();
                foreach (var source in sources)
                {
                    LogSources.Add(source);
                }

                if (LogSources.Contains("System"))
                {
                    SelectedLogSource = "System";
                }
                else if (LogSources.Count > 0)
                {
                    SelectedLogSource = LogSources[0];
                }
            });
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine($"Invalid operation while loading log sources: {ex.Message}");
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"IO error while loading log sources: {ex.Message}");
        }
    }

    [SupportedOSPlatform("windows")]
    private void LoadAvailableLevelsForSource()
    {
        if (string.IsNullOrEmpty(SelectedLogSource))
        {
            return;
        }

        var previousSelection = SelectedLogLevel;

        LogLevels.Clear();
        LogLevels.AddRange(WindowsEventLogSource.GetLevelsForLog(SelectedLogSource));

        SelectedLogLevel = !string.IsNullOrEmpty(previousSelection) && LogLevels.Contains(previousSelection)
            ? previousSelection
            : LogLevels[0];

        TextBlock = $"Available levels loaded for {SelectedLogSource}";
    }

    private async Task InitializeDatabaseAsync()
    {
        try
        {
            await _databaseInitializer.InitializeAsync();
            Debug.WriteLine("Database initialized successfully");
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or IOException)
        {
            Debug.WriteLine($"Database initialization error: {ex}");
            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = $"Database initialization failed: {ex.Message}");
        }
    }

    private void InitializeDatabaseMode()
    {
        PaginationViewModel = _paginationViewModelFactory(_logRepository);
        _ = LoadSessionsAsync();
        _ = PaginationViewModel.LoadLogsAsync();
    }

    private async Task LoadSessionsAsync()
    {
        try
        {
            var sessions = await _logRepository.GetSessionIdsAsync();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                AvailableSessions.Clear();
                AvailableSessions.Add("All Sessions");
                foreach (var session in sessions)
                {
                    AvailableSessions.Add(session);
                }

                SelectedSession = "All Sessions";
            });
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine($"Error loading sessions: {ex.Message}");
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"IO error loading sessions: {ex.Message}");
        }
    }

    private void ApplySessionFilter()
    {
        if (PaginationViewModel == null) return;

        var sessionFilter = SelectedSession == "All Sessions" ? null : SelectedSession;
        PaginationViewModel.SetFilters(sessionId: sessionFilter);
    }

    private async Task CheckDatabaseRecordsAsync()
    {
        try
        {
            var stats = await _logRepository.GetLogStatisticsAsync();
            var totalCount = stats.Values.Sum();
            var hasRecords = totalCount > 0;

            await Dispatcher.UIThread.InvokeAsync(() => { HasDatabaseRecords = hasRecords; });
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine($"Invalid operation while checking database records: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() => { HasDatabaseRecords = false; });
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"IO error while checking database records: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() => { HasDatabaseRecords = false; });
        }
    }

    private bool CanClearHistory()
    {
        return UseDatabaseMode && HasDatabaseRecords;
    }

    private void UpdateCanSaveState()
    {
        CanSave = _uniqueLogCount > 0 && !string.IsNullOrEmpty(SelectedFormat);
        (SaveCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
    }

    private bool CanStartMonitoring() =>
        !UseDatabaseMode &&
        !string.IsNullOrEmpty(SelectedLogSource) &&
        !string.IsNullOrEmpty(SelectedLogLevel) &&
        !string.IsNullOrEmpty(SelectedTime) &&
        !_monitor.IsMonitoring;

    private bool CanStopMonitoring() => !UseDatabaseMode && _monitor.IsMonitoring;

    [SupportedOSPlatform("windows")]
    private void StartMonitoring()
    {
        if (!CanStartMonitoring()) return;

        if (!IsElevated && string.Equals(SelectedLogSource, SecurityLogName, StringComparison.OrdinalIgnoreCase))
        {
            TextBlock = "Reading the Security log requires administrator rights. Use 'Restart as Administrator'.";
            return;
        }

        var period = SelectedTime switch
        {
            "Last hour" => TimeSpan.FromHours(1),
            "Last 24 hours" => TimeSpan.FromDays(1),
            "Last 3 days" => TimeSpan.FromDays(3),
            "Last 7 days" => TimeSpan.FromDays(7),
            _ => TimeSpan.Zero
        };

        if (period == TimeSpan.Zero)
        {
            TextBlock = $"Error: Unknown time interval '{SelectedTime}'.";
            return;
        }

        IsLoading = true;
        TextBlock = "Starting monitoring...";
        OutputLines.Clear();
        _seenRecordIds.Clear();
        _uniqueLogCount = 0;
        _lastMonitoringError = null;
        UpdateCanSaveState();

        _processingCts?.Cancel();
        _processingCts?.Dispose();
        _processingCts = new CancellationTokenSource();
        var processingToken = _processingCts.Token;

        _currentSessionId = $"Session_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{SelectedLogSource}";

        // The level and the period are filtered by the event log service.
        var reader = new WindowsEventLogSource(SelectedLogSource, SelectedLogLevel, period);

        // Captured per session: a late batch of a stopped session must not use the next session's settings.
        var logSource = SelectedLogSource;
        var logLevel = SelectedLogLevel;
        var sessionId = _currentSessionId;

        _onLogsChangedHandler = (_, args) =>
            _ = ProcessNewLogsAsync(args.Logs, logSource, logLevel, sessionId, processingToken);

        _monitor.LogsChanged += _onLogsChangedHandler;
        _monitor.Monitor(reader);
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
            var newUniqueLevelLogs = logs
                .Where(log => log.RecordId is not { } id || _seenRecordIds.TryAdd(id, 0))
                .ToList();

            if (newUniqueLevelLogs.Count == 0) return;

            EnqueueSaveToDatabase(newUniqueLevelLogs, sessionId);

            foreach (var batch in newUniqueLevelLogs.Chunk(OutputBatchSize))
            {
                if (cancellationToken.IsCancellationRequested) return;

                // Background priority keeps the window responsive while a large first read is appended.
                await Dispatcher.UIThread.InvokeAsync(
                    () => AppendToOutput(batch, logSource, logLevel, sessionId),
                    DispatcherPriority.Background,
                    cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fire-and-forget boundary: an exception here would otherwise be unobserved.
            Debug.WriteLine($"Error processing monitored logs: {ex}");
        }
    }

    private void AppendToOutput(LogEntry[] batch, string logSource, string logLevel, string sessionId)
    {
        OutputLines.AddRange(batch.Select(log => log.ToString()));

        var overflow = OutputLines.Count - MaxOutputLines;
        if (overflow > 0)
        {
            OutputLines.RemoveRange(0, overflow);
        }

        _uniqueLogCount += batch.Length;
        UpdateCanSaveState();

        var shownNote = _uniqueLogCount > MaxOutputLines ? $", showing last {MaxOutputLines}" : string.Empty;
        TextBlock =
            $"Monitoring {logSource}... Unique '{logLevel}' logs found: {_uniqueLogCount}{shownNote} (Session: {sessionId})";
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

    /// <summary>
    /// Completes when every batch received so far has been written to the database.
    /// </summary>
    private Task WaitForPendingSavesAsync()
    {
        lock (_saveChainLock)
        {
            return _saveChain;
        }
    }

    private async Task SaveLogsToDatabaseAsync(List<LogEntry> logs, string sessionId)
    {
        try
        {
            await _logRepository.SaveLogsAsync(logs, sessionId);
            Debug.WriteLine($"Bulk saved {logs.Count} logs to database");

            _statisticsService.InvalidateCache(sessionId);

            await CheckDatabaseRecordsAsync();

            if (DashboardViewModel != null)
            {
                await DashboardViewModel.LoadSessionsAsync();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Data.Common.DbException)
        {
            Debug.WriteLine($"Error saving logs to database: {ex.Message}");
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"IO error saving logs to database: {ex.Message}");
        }
    }

    private async Task ViewHistoryAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            TextBlock = "Loading history from database...";
            IsLoading = true;
        });

        try
        {
            var sessions = await _logRepository.GetSessionIdsAsync();

            if (sessions.Count == 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    TextBlock = "No history found in database.";
                    HasDatabaseRecords = false;
                    IsLoading = false;
                });
                return;
            }

            var stats = await _logRepository.GetLogStatisticsAsync();
            var statsText = string.Join(", ", stats.Select(kvp => $"{kvp.Key}: {kvp.Value}"));
            var totalCount = stats.Values.Sum();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                UseDatabaseMode = true;
                HasDatabaseRecords = totalCount > 0;
                TextBlock = $"History loaded. Total sessions: {sessions.Count}. Statistics: {statsText}";
            });

            if (PaginationViewModel != null)
            {
                await PaginationViewModel.LoadLogsAsync();
            }
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine($"Error loading history: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                TextBlock = $"Error loading history: {ex.Message}";
                IsLoading = false;
            });
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"IO error loading history: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                TextBlock = $"IO error loading history: {ex.Message}";
                IsLoading = false;
            });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => { IsLoading = false; });
        }
    }

    private async Task ClearOldHistoryAsync()
    {
        var totalCount = (await _logRepository.GetLogStatisticsAsync()).Values.Sum();
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            "Clear all history",
            $"Delete all {totalCount} log entries from every session in the database?{Environment.NewLine}{Environment.NewLine}" +
            "This cannot be undone.",
            "Delete All",
            isDestructive: true);

        if (!confirmed)
        {
            TextBlock = "Clearing history was cancelled.";
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            TextBlock = "Clearing all history...";
            IsLoading = true;
        });

        try
        {
            var deletedCount = await _logRepository.ClearAllLogsAsync();

            _statisticsService.InvalidateCache();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                TextBlock = $"Deleted {deletedCount} log entries. Database cleared.";
            });

            await CheckDatabaseRecordsAsync();

            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (UseDatabaseMode && PaginationViewModel != null)
                {
                    await PaginationViewModel.LoadLogsAsync();
                }

                if (DashboardViewModel != null)
                {
                    await DashboardViewModel.LoadSessionsAsync();
                    await DashboardViewModel.LoadDashboardDataAsync();
                }
            });
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine($"Error clearing history: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() => { TextBlock = $"Error clearing history: {ex.Message}"; });
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"IO error clearing history: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() => { TextBlock = $"IO error clearing history: {ex.Message}"; });
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => { IsLoading = false; });
        }
    }

    private void StopMonitoring()
    {
        TextBlock = "Stopping monitoring...";

        try
        {
            _processingCts?.Cancel();

            if (_monitor.IsMonitoring)
            {
                _monitor.StopMonitoring();
            }

            if (_onLogsChangedHandler is not null)
            {
                _monitor.LogsChanged -= _onLogsChangedHandler;
                _onLogsChangedHandler = null;
            }
        }
        catch (InvalidOperationException ex)
        {
            Debug.WriteLine($"Invalid operation while stopping monitoring: {ex.Message}");
            throw;
        }
    }

    private async Task SaveLogsAsync()
    {
        if (string.IsNullOrEmpty(SelectedFormat) || _uniqueLogCount == 0 || string.IsNullOrEmpty(_currentSessionId))
        {
            TextBlock = "No logs to save or format not selected.";
            return;
        }

        TextBlock = "Saving logs...";
        IsLoading = true;

        try
        {
            // Every monitored entry is in the database: export the session from there instead of keeping it in memory.
            await WaitForPendingSavesAsync();
            var sessionLogs = await LoadAllSessionLogsAsync(_currentSessionId);

            var filePath = await _exportService.ExportLogsAsync(
                sessionLogs,
                SelectedFormat
            );

            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = $"Logs saved to: {filePath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Debug.WriteLine($"Error saving logs: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = $"Error saving logs: {ex.Message}");
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsLoading = false);
        }
    }

    private void OpenLogFolder()
    {
        _fileSystemService.OpenFolder(DefaultLogFolderPath, UpdateTextBlockOnUiThread);
    }

    private async Task ArchiveLogFolderAsync()
    {
        TextBlock = "Archiving...";
        IsLoading = true;

        await Task.Run(() =>
        {
            _fileSystemService.ArchiveLatestFolder(DefaultLogFolderPath, UpdateTextBlockOnUiThread);
        });

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsLoading = false;
            (_sendEmailCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
        });
    }

    private async Task SendEmailAsync()
    {
        TextBlock = "Sending email...";
        IsLoading = true;
        try
        {
            var zipFiles = Directory.GetFiles(DefaultLogFolderPath, "*.zip");
            if (zipFiles.Length == 0)
            {
                TextBlock = "No archive files found to send.";
                IsLoading = false;
                return;
            }

            var latestZipFile = zipFiles.MaxBy(File.GetCreationTimeUtc);

            if (latestZipFile is null)
            {
                TextBlock = "Could not determine latest archive file.";
                IsLoading = false;
                return;
            }

            await _emailService.SendEmailAsync(
                "Log Analysis Recipient",
                UserEmail,
                "AzioEventLogAnalyzer - Logs",
                $"Please find the latest log archive attached ({Path.GetFileName(latestZipFile)}).",
                latestZipFile);

            TextBlock = "Email sent successfully.";
        }
        catch (InvalidOperationException ex)
        {
            // Configuration, authentication, TLS and rejected-command errors (see EmailSender).
            Debug.WriteLine($"Error sending email: {ex.Message}");
            TextBlock = $"Error sending email: {ex.Message}";
        }
        catch (IOException ex)
        {
            // Network, timeout, protocol and attachment errors (see EmailSender).
            Debug.WriteLine($"IO error sending email: {ex.Message}");
            TextBlock = $"Error sending email: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private const string SecurityLogName = "Security";

    private void RestartAsAdministrator()
    {
        if (_monitor.IsMonitoring)
        {
            StopMonitoring();
        }

        // On success the application shuts down (App handles ElevatedInstanceStarted).
        if (!_elevationService.TryRestartElevated())
        {
            TextBlock = "Restart as administrator was cancelled.";
        }
    }

    private void OnLogDirectoryChanged(object sender, FileSystemEventArgs e)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            OnPropertyChanged(nameof(IsFolderExists));
            (OpenFolderCommand as RelayCommand)?.OnCanExecuteChanged();
            (ArchiveLatestFolderCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
            (_sendEmailCommand as AsyncRelayCommand)?.OnCanExecuteChanged();
        });
    }

    private void OnMonitoringFailed(object? sender, MonitoringFailedEventArgs e)
    {
        Dispatcher.UIThread.Post(() => _lastMonitoringError = e.Message);
    }

    private async void OnMonitoringStateChanged(object? sender, EventArgs e)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            (StartCommand as RelayCommand)?.OnCanExecuteChanged();
            (StopCommand as RelayCommand)?.OnCanExecuteChanged();

            OnPropertyChanged(nameof(CanToggleDatabaseMode));
            OnPropertyChanged(nameof(IsMonitoring));

            if (_monitor.IsMonitoring)
            {
                TextBlock = "Monitoring started.";
                IsLoading = false;
            }
            else
            {
                TextBlock = _lastMonitoringError is null
                    ? "Monitoring stopped."
                    : $"Monitoring stopped: {_lastMonitoringError}";
                IsLoading = false;

                _statisticsService.InvalidateCache();

                if (DashboardViewModel != null)
                {
                    await DashboardViewModel.LoadSessionsAsync();
                    await DashboardViewModel.LoadDashboardDataAsync();
                }
            }
        });
    }

    private bool CanExportSession()
    {
        return UseDatabaseMode &&
               !string.IsNullOrEmpty(SelectedSession) &&
               SelectedSession != "All Sessions" &&
               !string.IsNullOrEmpty(SelectedFormat);
    }

    private async Task OpenSettingsAsync()
    {
        var settingsVm = new SettingsViewModel(_settingsService, _emailService);
        await _dialogService.ShowSettingsDialogAsync(settingsVm);
    }

    private async Task ExportSessionLogsAsync()
    {
        if (string.IsNullOrEmpty(SelectedSession) || SelectedSession == "All Sessions")
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = "Please select a specific session to export.");
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsLoading = true;
            TextBlock = $"Exporting session '{SelectedSession}'...";
        });

        try
        {
            var allLogs = await LoadAllSessionLogsAsync(SelectedSession);

            if (allLogs.Count == 0)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    TextBlock = "No logs found in the selected session.";
                    IsLoading = false;
                });
                return;
            }

            var filePath = await _exportService.ExportLogsAsync(
                allLogs,
                SelectedFormat,
                SelectedSession
            );

            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = $"Exported {allLogs.Count} logs from session '{SelectedSession}' to: {filePath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Debug.WriteLine($"Error exporting session logs: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = $"Error exporting logs: {ex.Message}");
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsLoading = false);
        }
    }

    private async Task<List<LogEntry>> LoadAllSessionLogsAsync(string sessionId)
    {
        var allLogs = new List<LogEntry>();
        const int pageSize = 1000;
        var currentPage = 1;
        int totalCount;

        do
        {
            var (logs, count) = await _logRepository.GetLogsAsync(
                currentPage,
                pageSize,
                levelFilter: null,
                startDate: null,
                endDate: null,
                sessionId: sessionId
            );

            allLogs.AddRange(logs);
            totalCount = count;
            currentPage++;

            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = $"Loading session logs... {allLogs.Count}/{totalCount}");
        } while (allLogs.Count < totalCount);

        return allLogs;
    }

    private bool CanDeleteSession()
    {
        return UseDatabaseMode &&
               !string.IsNullOrEmpty(SelectedSession) &&
               SelectedSession != "All Sessions";
    }

    private async Task DeleteSessionAsync()
    {
        if (string.IsNullOrEmpty(SelectedSession) || SelectedSession == "All Sessions")
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = "Please select a specific session to delete.");
            return;
        }

        var sessionToDelete = SelectedSession;

        var sessionCount = (await _logRepository.GetLogStatisticsAsync(sessionToDelete)).Values.Sum();
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            "Delete session",
            $"Delete session '{sessionToDelete}' and its {sessionCount} log entries?{Environment.NewLine}{Environment.NewLine}" +
            "This cannot be undone.",
            "Delete",
            isDestructive: true);

        if (!confirmed)
        {
            TextBlock = "Deleting the session was cancelled.";
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsLoading = true;
            TextBlock = $"Deleting session '{sessionToDelete}'...";
        });

        try
        {
            var deletedCount = await _logRepository.DeleteSessionAsync(sessionToDelete);

            _statisticsService.InvalidateCache(sessionToDelete);
            _statisticsService.InvalidateCache();

            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                TextBlock = $"Deleted {deletedCount} logs from session '{sessionToDelete}'.";

                AvailableSessions.Remove(sessionToDelete);
                SelectedSession = "All Sessions";

                if (PaginationViewModel != null)
                {
                    await PaginationViewModel.LoadLogsAsync();
                }

                if (DashboardViewModel != null)
                {
                    await DashboardViewModel.LoadSessionsAsync();
                    await DashboardViewModel.LoadDashboardDataAsync();
                }
            });

            await CheckDatabaseRecordsAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            Debug.WriteLine($"Error deleting session: {ex.Message}");
            await Dispatcher.UIThread.InvokeAsync(() =>
                TextBlock = $"Error deleting session: {ex.Message}");
        }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() => IsLoading = false);
        }
    }

    private void UpdateTextBlockOnUiThread(string message)
    {
        Dispatcher.UIThread.InvokeAsync(() => TextBlock = message);
    }

    private bool _disposedValue;

    public async ValueTask DisposeAsync()
    {
        if (_disposedValue) return;

        try
        {
            if (_monitor.IsMonitoring)
            {
                StopMonitoring();
            }

            if (_processingCts != null)
            {
                await _processingCts.CancelAsync();
                _processingCts.Dispose();
            }

            _monitor.MonitoringStarted -= OnMonitoringStateChanged;
            _monitor.MonitoringStopped -= OnMonitoringStateChanged;
            _monitor.MonitoringFailed -= OnMonitoringFailed;

            _folderWatcher.Created -= OnLogDirectoryChanged;
            _folderWatcher.Deleted -= OnLogDirectoryChanged;
            _folderWatcher.Renamed -= OnLogDirectoryChanged;
            _folderWatcher.EnableRaisingEvents = false;
            _folderWatcher.Dispose();

            if (_monitor is IDisposable disposableMonitor)
            {
                disposableMonitor.Dispose();
            }

            if (DashboardViewModel != null)
            {
                await DashboardViewModel.DisposeAsync();
            }
        }
        catch (ObjectDisposedException ex)
        {
            Debug.WriteLine($"Object already disposed during cleanup: {ex.Message}");
        }

        _disposedValue = true;
        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        if (_disposedValue) return;

        try
        {
            if (_monitor.IsMonitoring)
            {
                StopMonitoring();
            }

            _processingCts?.Cancel();
            _processingCts?.Dispose();

            _monitor.MonitoringStarted -= OnMonitoringStateChanged;
            _monitor.MonitoringStopped -= OnMonitoringStateChanged;
            _monitor.MonitoringFailed -= OnMonitoringFailed;

            _folderWatcher.Created -= OnLogDirectoryChanged;
            _folderWatcher.Deleted -= OnLogDirectoryChanged;
            _folderWatcher.Renamed -= OnLogDirectoryChanged;
            _folderWatcher.EnableRaisingEvents = false;
            _folderWatcher.Dispose();

            if (_monitor is IDisposable disposableMonitor)
            {
                disposableMonitor.Dispose();
            }
        }
        catch (ObjectDisposedException ex)
        {
            Debug.WriteLine($"Object already disposed during cleanup: {ex.Message}");
        }

        _disposedValue = true;
        GC.SuppressFinalize(this);
    }
}
