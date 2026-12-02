using System.Data.Common;
using System.Diagnostics;
using System.Windows.Input;
using Avalonia.Collections;
using LogAnalyzerForWindows.Commands;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.ViewModels;

/// <remarks>
/// All members are used from the UI thread. Every user action starts exactly one load;
/// a response that arrives after a newer load was started is discarded, so pages never appear out of order.
/// </remarks>
internal sealed class PaginationViewModel : ViewModelBase
{
    private readonly ILogRepository _repository;

    private int _currentPage = 1;
    private int _totalPages = 1;
    private int _pageSize = 50;
    private int _totalRecords;
    private string? _levelFilter;
    private DateTime? _startDate;
    private DateTime? _endDate;
    private string? _currentSessionId;
    private string? _searchText;
    private int? _eventIdFilter;
    private string? _sourceFilter;
    private bool _isLoading;
    private int _loadVersion;
    private int _filterOptionsVersion;

    public AvaloniaList<LogEntry> CurrentPageLogs { get; } = [];
    public AvaloniaList<int> PageSizes { get; } = [25, 50, 100, 200, 500];
    public AvaloniaList<string> AvailableSources { get; } = [];
    public AvaloniaList<int> AvailableEventIds { get; } = [];

    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            if (SetProperty(ref _currentPage, value))
            {
                _ = LoadLogsAsync();
            }
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        private set => SetProperty(ref _totalPages, value);
    }

    public int PageSize
    {
        get => _pageSize;
        set
        {
            if (SetProperty(ref _pageSize, value))
            {
                ReloadFromFirstPage();
            }
        }
    }

    public int TotalRecords
    {
        get => _totalRecords;
        private set => SetProperty(ref _totalRecords, value);
    }

    public string? SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
            }
        }
    }

    public int? EventIdFilter
    {
        get => _eventIdFilter;
        set
        {
            if (SetProperty(ref _eventIdFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                ReloadFromFirstPage();
            }
        }
    }

    public string? SourceFilter
    {
        get => _sourceFilter;
        set
        {
            if (SetProperty(ref _sourceFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                ReloadFromFirstPage();
            }
        }
    }

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(_searchText) ||
        _eventIdFilter.HasValue ||
        !string.IsNullOrWhiteSpace(_sourceFilter);

    public string PageInfo => $"Page {CurrentPage} of {TotalPages} (Total: {TotalRecords} records)";

    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    public ICommand FirstPageCommand { get; }
    public ICommand PreviousPageCommand { get; }
    public ICommand NextPageCommand { get; }
    public ICommand LastPageCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand SearchCommand { get; }
    public ICommand ClearFiltersCommand { get; }

    public PaginationViewModel(ILogRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));

        FirstPageCommand = new RelayCommand(() => CurrentPage = 1, () => CurrentPage > 1);
        PreviousPageCommand = new RelayCommand(() => CurrentPage--, () => CurrentPage > 1);
        NextPageCommand = new RelayCommand(() => CurrentPage++, () => CurrentPage < TotalPages);
        LastPageCommand = new RelayCommand(() => CurrentPage = TotalPages, () => CurrentPage < TotalPages);
        RefreshCommand = new AsyncRelayCommand(LoadLogsAsync);
        SearchCommand = new RelayCommand(ReloadFromFirstPage);
        ClearFiltersCommand = new RelayCommand(ClearAllFilters);
    }

    private void ClearAllFilters()
    {
        _searchText = null;
        _eventIdFilter = null;
        _sourceFilter = null;
        _levelFilter = null;

        OnPropertiesChanged(nameof(SearchText), nameof(EventIdFilter), nameof(SourceFilter), nameof(HasActiveFilters));

        ReloadFromFirstPage();
    }

    /// <summary>
    /// Goes to page 1 and loads it once. Setting the backing field avoids the second load
    /// that the <see cref="CurrentPage"/> setter would start.
    /// </summary>
    private void ReloadFromFirstPage()
    {
        if (_currentPage != 1)
        {
            _currentPage = 1;
            OnPropertyChanged(nameof(CurrentPage));
        }

        _ = LoadLogsAsync();
    }

    public async Task LoadLogsAsync()
    {
        var version = ++_loadVersion;
        IsLoading = true;

        try
        {
            var (logs, totalCount) = await _repository.GetLogsAsync(
                _currentPage,
                _pageSize,
                _levelFilter,
                _startDate,
                _endDate,
                _currentSessionId,
                _searchText,
                _eventIdFilter,
                _sourceFilter);

            if (version != _loadVersion)
            {
                return; // A newer load was started while this one was running.
            }

            CurrentPageLogs.Clear();
            CurrentPageLogs.AddRange(logs);

            TotalRecords = totalCount;
            TotalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)_pageSize));

            OnPropertyChanged(nameof(PageInfo));
            UpdateCommandStates();

            if (_currentPage > TotalPages)
            {
                // The data shrank (e.g. a session was deleted): show the last existing page instead of an empty one.
                CurrentPage = TotalPages;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            Debug.WriteLine($"Error while loading logs: {ex.Message}");
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    public async Task LoadFilterOptionsAsync()
    {
        var version = ++_filterOptionsVersion;

        try
        {
            var sources = await _repository.GetDistinctSourcesAsync(_currentSessionId);
            var eventIds = await _repository.GetDistinctEventIdsAsync(_currentSessionId);

            if (version != _filterOptionsVersion)
            {
                return;
            }

            AvailableSources.Clear();
            AvailableSources.Add(string.Empty);
            AvailableSources.AddRange(sources);

            AvailableEventIds.Clear();
            AvailableEventIds.AddRange(eventIds);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or DbException)
        {
            Debug.WriteLine($"Error while loading filter options: {ex.Message}");
        }
    }

    public void SetFilters(string? level = null, DateTime? start = null, DateTime? end = null, string? sessionId = null)
    {
        _levelFilter = level;
        _startDate = start;
        _endDate = end;
        _currentSessionId = sessionId;

        _ = LoadFilterOptionsAsync();
        ReloadFromFirstPage();
    }

    private void UpdateCommandStates()
    {
        (FirstPageCommand as RelayCommand)?.OnCanExecuteChanged();
        (PreviousPageCommand as RelayCommand)?.OnCanExecuteChanged();
        (NextPageCommand as RelayCommand)?.OnCanExecuteChanged();
        (LastPageCommand as RelayCommand)?.OnCanExecuteChanged();
    }
}
