using Microsoft.Extensions.Logging;
using System.Data.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.ViewModels;

/// <remarks>
/// All members are used from the UI thread. Every user action starts exactly one load;
/// a response that arrives after a newer load was started is discarded, so pages never appear out of order.
/// </remarks>
internal sealed partial class PaginationViewModel(ILogRepository repository, ILogger<PaginationViewModel> logger)
    : ObservableObject
{
    private string? _sessionId;
    private int _loadVersion;
    private int _filterOptionsVersion;
    private bool _suppressPageLoad;

    public RangeObservableCollection<LogEntry> CurrentPageLogs { get; } = [];
    public RangeObservableCollection<int> PageSizes { get; } = [25, 50, 100, 200, 500];
    public RangeObservableCollection<string> AvailableSources { get; } = [];
    public RangeObservableCollection<int> AvailableEventIds { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageInfo))]
    [NotifyCanExecuteChangedFor(nameof(FirstPageCommand), nameof(PreviousPageCommand), nameof(NextPageCommand), nameof(LastPageCommand))]
    public partial int CurrentPage { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageInfo))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand), nameof(LastPageCommand))]
    public partial int TotalPages { get; private set; } = 1;

    [ObservableProperty]
    public partial int PageSize { get; set; } = 50;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageInfo))]
    public partial int TotalRecords { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    public partial string? SearchText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    public partial int? EventIdFilter { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    public partial string? SourceFilter { get; set; }

    /// <summary>
    /// An EventData field that must equal <see cref="FieldValue"/> (applied by Search, like the search text).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    public partial string? FieldName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters))]
    public partial string? FieldValue { get; set; }

    /// <summary>
    /// Shows only one kind of event (set from the grouped view's "Show events").
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveFilters), nameof(IsFingerprintFilterActive))]
    public partial string? FingerprintFilter { get; set; }

    /// <summary>
    /// Includes kinds of events the user muted (hidden by default).
    /// </summary>
    [ObservableProperty]
    public partial bool ShowMuted { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>The entry selected in the list (shown in the details panel).</summary>
    [ObservableProperty]
    public partial LogEntry? SelectedLog { get; set; }

    public bool IsFingerprintFilterActive => !string.IsNullOrEmpty(FingerprintFilter);

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(SearchText) ||
        EventIdFilter.HasValue ||
        !string.IsNullOrWhiteSpace(SourceFilter) ||
        (!string.IsNullOrWhiteSpace(FieldName) && !string.IsNullOrWhiteSpace(FieldValue)) ||
        IsFingerprintFilterActive;

    /// <summary>
    /// The session and filters currently applied.
    /// </summary>
    public LogFilter CurrentFilter => new()
    {
        SessionId = _sessionId,
        SearchText = SearchText,
        EventId = EventIdFilter,
        Source = SourceFilter,
        FieldName = FieldName,
        FieldValue = FieldValue,
        Fingerprint = FingerprintFilter,
        IncludeMuted = ShowMuted
    };

    /// <summary>
    /// Raised when the session or a filter changed and the entries are reloaded from the first page.
    /// </summary>
    public event EventHandler? FiltersChanged;

    public string PageInfo => $"Page {CurrentPage} of {TotalPages} (Total: {TotalRecords} records)";

    partial void OnCurrentPageChanged(int value)
    {
        if (!_suppressPageLoad)
        {
            _ = LoadLogsAsync();
        }
    }

    partial void OnPageSizeChanged(int value) => ReloadFromFirstPage();

    partial void OnEventIdFilterChanged(int? value) => ReloadFromFirstPage();

    partial void OnSourceFilterChanged(string? value) => ReloadFromFirstPage();

    partial void OnFingerprintFilterChanged(string? value) => ReloadFromFirstPage();

    partial void OnShowMutedChanged(bool value) => ReloadFromFirstPage();

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void FirstPage() => CurrentPage = 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void PreviousPage() => CurrentPage--;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void NextPage() => CurrentPage++;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void LastPage() => CurrentPage = TotalPages;

    private bool CanGoBack() => CurrentPage > 1;

    private bool CanGoForward() => CurrentPage < TotalPages;

    [RelayCommand]
    private Task RefreshAsync() => LoadLogsAsync();

    [RelayCommand]
    private void Search() => ReloadFromFirstPage();

    [RelayCommand]
    private void ClearFilters()
    {
        // Set together, then load once (each filter setter would otherwise start its own load).
        _suppressPageLoad = true;
        try
        {
            SearchText = null;
            EventIdFilter = null;
            SourceFilter = null;
            FieldName = null;
            FieldValue = null;
            FingerprintFilter = null;
        }
        finally
        {
            _suppressPageLoad = false;
        }

        ReloadFromFirstPage();
    }

    /// <summary>The current filters under a name (the session is not included).</summary>
    public SavedFilter ToSavedFilter(string name) => new()
    {
        Name = name,
        SearchText = SearchText,
        EventId = EventIdFilter,
        Source = SourceFilter,
        FieldName = FieldName,
        FieldValue = FieldValue
    };

    /// <summary>Replaces the filters with saved ones and loads the first page once.</summary>
    public void ApplySavedFilter(SavedFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        _suppressPageLoad = true;
        try
        {
            SearchText = filter.SearchText;
            EventIdFilter = filter.EventId;
            SourceFilter = filter.Source;
            FieldName = filter.FieldName;
            FieldValue = filter.FieldValue;
            FingerprintFilter = null;
        }
        finally
        {
            _suppressPageLoad = false;
        }

        ReloadFromFirstPage();
    }

    /// <summary>
    /// Shows the entries of one session (<see langword="null"/> = all sessions) from the first page.
    /// </summary>
    public void SetSession(string? sessionId)
    {
        _sessionId = sessionId;
        _ = LoadFilterOptionsAsync();
        ReloadFromFirstPage();
    }

    /// <summary>
    /// Goes to page 1 and loads it exactly once.
    /// </summary>
    private void ReloadFromFirstPage()
    {
        if (_suppressPageLoad)
        {
            return;
        }

        _suppressPageLoad = true;
        try
        {
            CurrentPage = 1;
        }
        finally
        {
            _suppressPageLoad = false;
        }

        _ = LoadLogsAsync();
        FiltersChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task LoadLogsAsync()
    {
        var version = ++_loadVersion;
        IsLoading = true;

        try
        {
            var (logs, totalCount) = await repository.GetLogsAsync(CurrentPage, PageSize, CurrentFilter);

            if (version != _loadVersion)
            {
                return; // A newer load was started while this one was running.
            }

            CurrentPageLogs.ReplaceAll(logs);

            TotalRecords = totalCount;
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)PageSize));

            if (CurrentPage > TotalPages)
            {
                // The data shrank (e.g. a session was deleted): show the last existing page instead of an empty one.
                CurrentPage = TotalPages;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogLoadFailed(logger, ex);
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    private async Task LoadFilterOptionsAsync()
    {
        var version = ++_filterOptionsVersion;

        try
        {
            var sources = await repository.GetDistinctSourcesAsync(_sessionId);
            var eventIds = await repository.GetDistinctEventIdsAsync(_sessionId);

            if (version != _filterOptionsVersion)
            {
                return;
            }

            AvailableSources.ReplaceAll([string.Empty, .. sources]);
            AvailableEventIds.ReplaceAll(eventIds);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            LogFilterOptionsFailed(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading a page of entries failed")]
    private static partial void LogLoadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Loading filter options failed")]
    private static partial void LogFilterOptionsFailed(ILogger logger, Exception exception);
}
