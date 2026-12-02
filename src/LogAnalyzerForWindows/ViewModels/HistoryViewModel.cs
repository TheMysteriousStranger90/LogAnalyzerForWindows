using Microsoft.Extensions.Logging;
using System.Data.Common;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.ViewModels.Messages;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// The database view: stored sessions, paged entries, exporting and deleting sessions, clearing the history.
/// </summary>
/// <remarks>Used from the UI thread; messages are sent on the UI thread.</remarks>
internal sealed partial class HistoryViewModel : ObservableObject, IDisposable, IRecipient<LogsSavedMessage>,
    IRecipient<EventTypeMarkChangedMessage>, IRecipient<HistoryChangedMessage>
{
    private readonly ILogRepository _logRepository;
    private readonly ILogStatisticsService _statisticsService;
    private readonly ILogExportService _exportService;
    private readonly IDialogService _dialogService;
    private readonly ISettingsService _settingsService;
    private readonly IEvtxImportService _importService;
    private readonly IMessenger _messenger;
    private readonly StatusViewModel _status;
    private readonly ILogger _logger;

    public HistoryViewModel(
        ILogRepository logRepository,
        ILogStatisticsService statisticsService,
        ILogExportService exportService,
        IDialogService dialogService,
        ISettingsService settingsService,
        IEvtxImportService importService,
        IMessenger messenger,
        StatusViewModel status,
        PaginationViewModel pagination,
        EventGroupsViewModel groups,
        EventDetailsViewModel details,
        ILogger<HistoryViewModel> logger)
    {
        _logger = logger;
        _logRepository = logRepository;
        _statisticsService = statisticsService;
        _exportService = exportService;
        _dialogService = dialogService;
        _settingsService = settingsService;
        _importService = importService;
        _messenger = messenger;
        _status = status;
        Pagination = pagination;
        Groups = groups;
        Details = details;

        SavedFilters.ReplaceAll(_settingsService.GetSettings().SavedFilters);

        Pagination.FiltersChanged += OnFiltersChanged;
        Pagination.PropertyChanged += OnSelectionChanged;
        Groups.PropertyChanged += OnSelectionChanged;
        Groups.ShowEventsRequested += OnShowEventsRequested;
        _messenger.RegisterAll(this);
    }

    public PaginationViewModel Pagination { get; }

    public EventGroupsViewModel Groups { get; }

    /// <summary>The selected entry, or the latest entry of the selected group.</summary>
    public EventDetailsViewModel Details { get; }

    /// <summary>Named filter sets from the settings file.</summary>
    public RangeObservableCollection<SavedFilter> SavedFilters { get; } = [];

    /// <summary>Choosing one applies its filters.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSavedFilterCommand))]
    public partial SavedFilter? SelectedSavedFilter { get; set; }

    partial void OnSelectedSavedFilterChanged(SavedFilter? value)
    {
        if (value is not null)
        {
            Pagination.ApplySavedFilter(value);
        }
    }

    /// <summary>
    /// Saves the current search and filters under a name; an existing filter with that name is replaced.
    /// </summary>
    [RelayCommand]
    private async Task SaveFilterAsync()
    {
        var name = await _dialogService.ShowTextInputDialogAsync(
            "Save filter", "Name for the current search and filters:", SelectedSavedFilter?.Name);
        if (name is null)
        {
            return;
        }

        var filter = Pagination.ToSavedFilter(name);
        List<SavedFilter> filters =
        [
            .. SavedFilters.Where(f => !string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)),
            filter
        ];
        filters.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

        if (await PersistSavedFiltersAsync(filters))
        {
            SelectedSavedFilter = filter;
            _status.Message = $"Filter '{name}' saved.";
        }
    }

    private bool CanDeleteSavedFilter() => SelectedSavedFilter is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteSavedFilter))]
    private async Task DeleteSavedFilterAsync()
    {
        if (SelectedSavedFilter is not { } filter)
        {
            return;
        }

        if (await PersistSavedFiltersAsync([.. SavedFilters.Where(f => f != filter)]))
        {
            _status.Message = $"Filter '{filter.Name}' deleted.";
        }
    }

    private async Task<bool> PersistSavedFiltersAsync(List<SavedFilter> filters)
    {
        try
        {
            await _settingsService.SaveSavedFiltersAsync(filters);
            SavedFilters.ReplaceAll(filters);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogOperationFailed(_logger, "saving filters", ex);
            _status.Message = $"Error saving filters: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Shows one row per kind of event instead of every entry.
    /// </summary>
    [ObservableProperty]
    public partial bool IsGroupedView { get; set; }

    partial void OnIsGroupedViewChanged(bool value)
    {
        if (value)
        {
            _ = Groups.LoadAsync(Pagination.CurrentFilter);
        }

        ShowSelectedDetails();
    }

    private void OnSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PaginationViewModel.SelectedLog) or nameof(EventGroupsViewModel.SelectedGroup))
        {
            ShowSelectedDetails();
        }
    }

    private void ShowSelectedDetails() =>
        _ = Details.ShowAsync(IsGroupedView ? Groups.SelectedGroup?.LatestEntryId : Pagination.SelectedLog?.Id);

    private void OnFiltersChanged(object? sender, EventArgs e)
    {
        // Filters changed away from the chosen saved filter (e.g. Clear Filters): deselect it,
        // so choosing it again applies it again.
        if (SelectedSavedFilter is { } saved && Pagination.ToSavedFilter(saved.Name) != saved)
        {
            SelectedSavedFilter = null;
        }

        if (IsGroupedView)
        {
            _ = Groups.LoadAsync(Pagination.CurrentFilter);
        }
    }

    private void OnShowEventsRequested(object? sender, string fingerprint)
    {
        Pagination.FingerprintFilter = fingerprint;
        IsGroupedView = false;
    }

    // Entries were deleted (retention, or a deletion here): sessions and pages may be gone.
    public void Receive(HistoryChangedMessage message)
    {
        _ = RefreshRecordsStateAsync();
        if (IsActive)
        {
            _ = LoadSessionsAsync();
        }
    }

    // A muted kind of event disappears from (or returns to) the list of entries.
    public void Receive(EventTypeMarkChangedMessage message) => _ = Pagination.LoadLogsAsync();

    public RangeObservableCollection<SessionFilterOption> AvailableSessions { get; } = [SessionFilterOption.AllSessions];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportSessionCommand), nameof(DeleteSessionCommand))]
    public partial SessionFilterOption? SelectedSession { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearHistoryCommand))]
    public partial bool HasDatabaseRecords { get; private set; }

    /// <summary>
    /// Set by the main window while the database view is shown.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearHistoryCommand), nameof(ExportSessionCommand), nameof(DeleteSessionCommand),
        nameof(ImportEvtxCommand))]
    public partial bool IsActive { get; set; }

    /// <summary>Progress of the running import, e.g. "Imported 12,000 events...".</summary>
    [ObservableProperty]
    public partial string ImportProgressText { get; private set; } = string.Empty;

    private bool CanImportEvtx() => IsActive;

    /// <summary>
    /// Imports an exported event log file (.evtx) into a new session and shows it.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanImportEvtx), IncludeCancelCommand = true)]
    private async Task ImportEvtxAsync(CancellationToken cancellationToken)
    {
        var path = await _dialogService.PickEvtxFileAsync();
        if (path is null)
        {
            return;
        }

        var fileName = Path.GetFileName(path);
        ImportProgressText = $"Reading {fileName}...";
        var progress = new Progress<int>(count =>
            ImportProgressText = string.Format(CultureInfo.CurrentCulture, "Imported {0:N0} events...", count));

        try
        {
            var result = await _importService.ImportAsync(path, progress, cancellationToken);
            if (result.Count == 0)
            {
                _status.Message = $"{fileName} contains no events.";
                return;
            }

            _messenger.Send(new LogsSavedMessage(result.SessionId));
            await LoadSessionsAsync();
            SelectedSession = SessionFilterOption.ForSession(result.SessionId);
            await RefreshRecordsStateAsync();

            _status.Message = $"Imported {result.Count} events from {fileName} into session '{result.SessionId}'.";
        }
        catch (OperationCanceledException)
        {
            _status.Message = "Import cancelled; nothing was kept.";
        }
        catch (Exception ex) when (ex is EventLogException or IOException or UnauthorizedAccessException or DbException
                                       or InvalidOperationException)
        {
            LogOperationFailed(_logger, "importing an event log file", ex);
            _status.Message = $"Import of {fileName} failed: {ex.Message}";
        }
        finally
        {
            ImportProgressText = string.Empty;
        }
    }

    private bool IsSpecificSessionSelected => SelectedSession is { IsAllSessions: false };

    partial void OnIsActiveChanged(bool value)
    {
        if (value)
        {
            _ = LoadSessionsAsync();
        }
    }

    partial void OnSelectedSessionChanged(SessionFilterOption? value)
    {
        if (IsActive)
        {
            Pagination.SetSession(value?.SessionId);
        }
    }

    public void Receive(LogsSavedMessage message) => _ = RefreshRecordsStateAsync();

    /// <summary>
    /// Updates <see cref="HasDatabaseRecords"/> (enables "Clear All History").
    /// </summary>
    public async Task RefreshRecordsStateAsync()
    {
        try
        {
            var stats = await _logRepository.GetLogStatisticsAsync();
            HasDatabaseRecords = stats.Values.Sum() > 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogOperationFailed(_logger, "checking database records", ex);
            HasDatabaseRecords = false;
        }
    }

    private async Task LoadSessionsAsync()
    {
        try
        {
            var sessions = await _logRepository.GetSessionIdsAsync();

            AvailableSessions.ReplaceAll([SessionFilterOption.AllSessions, .. sessions.Select(SessionFilterOption.ForSession)]);

            if (SelectedSession == SessionFilterOption.AllSessions)
            {
                // The selection did not change, so OnSelectedSessionChanged will not reload the entries.
                Pagination.SetSession(null);
            }
            else
            {
                SelectedSession = SessionFilterOption.AllSessions;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogOperationFailed(_logger, "loading sessions", ex);
            _status.Message = $"Error loading sessions: {ex.Message}";
        }
    }

    private bool CanExportSession() => IsActive && IsSpecificSessionSelected;

    /// <summary>
    /// Exports the selected session. The parameter is the export format (TXT, JSON).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExportSession))]
    private async Task ExportSessionAsync(string? format)
    {
        if (SelectedSession?.SessionId is not { } sessionId || string.IsNullOrEmpty(format))
        {
            _status.Message = "Please select a specific session to export.";
            return;
        }

        _status.IsBusy = true;
        _status.Message = $"Exporting session '{sessionId}'...";

        try
        {
            var logs = await _logRepository.GetSessionLogsAsync(sessionId);
            if (logs.Count == 0)
            {
                _status.Message = "No logs found in the selected session.";
                return;
            }

            var filePath = await _exportService.ExportLogsAsync(logs, format, sessionId);
            _status.Message = $"Exported {logs.Count} logs from session '{sessionId}' to: {filePath}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or DbException)
        {
            LogOperationFailed(_logger, "exporting a session", ex);
            _status.Message = $"Error exporting logs: {ex.Message}";
        }
        finally
        {
            _status.IsBusy = false;
        }
    }

    private bool CanDeleteSession() => IsActive && IsSpecificSessionSelected;

    [RelayCommand(CanExecute = nameof(CanDeleteSession))]
    private async Task DeleteSessionAsync()
    {
        if (SelectedSession?.SessionId is not { } sessionId)
        {
            _status.Message = "Please select a specific session to delete.";
            return;
        }

        var sessionCount = (await _logRepository.GetLogStatisticsAsync(sessionId)).Values.Sum();
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            "Delete session",
            $"Delete session '{sessionId}' and its {sessionCount} log entries?{Environment.NewLine}{Environment.NewLine}" +
            "This cannot be undone.",
            "Delete",
            isDestructive: true);

        if (!confirmed)
        {
            _status.Message = "Deleting the session was cancelled.";
            return;
        }

        _status.IsBusy = true;
        _status.Message = $"Deleting session '{sessionId}'...";

        try
        {
            var deletedCount = await _logRepository.DeleteSessionAsync(sessionId);
            await _statisticsService.InvalidateCacheAsync();

            _status.Message = $"Deleted {deletedCount} logs from session '{sessionId}'.";

            await LoadSessionsAsync();
            await RefreshRecordsStateAsync();
            _messenger.Send(new HistoryChangedMessage());
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogOperationFailed(_logger, "deleting a session", ex);
            _status.Message = $"Error deleting session: {ex.Message}";
        }
        finally
        {
            _status.IsBusy = false;
        }
    }

    private bool CanClearHistory() => IsActive && HasDatabaseRecords;

    [RelayCommand(CanExecute = nameof(CanClearHistory))]
    private async Task ClearHistoryAsync()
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
            _status.Message = "Clearing history was cancelled.";
            return;
        }

        _status.IsBusy = true;
        _status.Message = "Clearing all history...";

        try
        {
            var deletedCount = await _logRepository.ClearAllLogsAsync();
            await _statisticsService.InvalidateCacheAsync();

            _status.Message = $"Deleted {deletedCount} log entries. Database cleared.";

            await LoadSessionsAsync();
            await RefreshRecordsStateAsync();
            _messenger.Send(new HistoryChangedMessage());
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogOperationFailed(_logger, "clearing the history", ex);
            _status.Message = $"Error clearing history: {ex.Message}";
        }
        finally
        {
            _status.IsBusy = false;
        }
    }

    public void Dispose()
    {
        Pagination.FiltersChanged -= OnFiltersChanged;
        Pagination.PropertyChanged -= OnSelectionChanged;
        Groups.PropertyChanged -= OnSelectionChanged;
        Groups.ShowEventsRequested -= OnShowEventsRequested;
        _messenger.UnregisterAll(this);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "History: {Operation} failed")]
    private static partial void LogOperationFailed(ILogger logger, string operation, Exception exception);
}
