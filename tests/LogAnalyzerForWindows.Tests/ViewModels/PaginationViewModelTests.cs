using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Tests.Infrastructure;
using LogAnalyzerForWindows.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class PaginationViewModelTests : IAsyncLifetime
{
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository();
        await _repository.SaveLogsAsync(TestLogs.Entries(120), "Session_A");
        await _repository.SaveLogsAsync(TestLogs.Entries(10), "Session_B");
    }

    private PaginationViewModel CreateViewModel() => new(_repository, NullLogger<PaginationViewModel>.Instance);

    [Fact]
    public async Task LoadLogsAsync_AllSessions_ShowsFirstPageAndTotals()
    {
        // Arrange
        var viewModel = CreateViewModel();

        // Act
        await viewModel.LoadLogsAsync();

        // Assert
        Assert.Equal(130, viewModel.TotalRecords);
        Assert.Equal(3, viewModel.TotalPages);
        Assert.Equal(50, viewModel.CurrentPageLogs.Count);
        Assert.Equal("Page 1 of 3 (Total: 130 records)", viewModel.PageInfo);
        Assert.False(viewModel.PreviousPageCommand.CanExecute(null));
        Assert.True(viewModel.NextPageCommand.CanExecute(null));
    }

    [Fact]
    public async Task LoadLogsAsync_PageBeyondTheData_MovesToTheLastPage()
    {
        // Arrange
        var viewModel = CreateViewModel();
        viewModel.SetSession("Session_B"); // 10 entries: one page
        viewModel.CurrentPage = 3; // e.g. the user was on page 3 before the data shrank

        // Act
        await viewModel.LoadLogsAsync();

        // Assert
        Assert.Equal(1, viewModel.CurrentPage);
        Assert.Equal(10, viewModel.TotalRecords);
    }

    [Fact]
    public async Task ClearFilters_ActiveFilters_ClearsThemAndShowsAllEntries()
    {
        // Arrange
        var viewModel = CreateViewModel();
        viewModel.SearchText = "Message 1";
        viewModel.EventIdFilter = 1000;
        Assert.True(viewModel.HasActiveFilters);

        // Act
        viewModel.ClearFiltersCommand.Execute(null);
        await viewModel.LoadLogsAsync();

        // Assert
        Assert.False(viewModel.HasActiveFilters);
        Assert.Equal(130, viewModel.TotalRecords);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }
}
