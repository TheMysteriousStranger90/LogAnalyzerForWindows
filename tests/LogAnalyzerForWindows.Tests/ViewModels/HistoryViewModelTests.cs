using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using LogAnalyzerForWindows.ViewModels;
using LogAnalyzerForWindows.ViewModels.Messages;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class HistoryViewModelTests : IAsyncLifetime
{
    private readonly FakeDialogService _dialogs = new();
    private readonly WeakReferenceMessenger _messenger = new();
    private readonly TempDirectory _exportRoot = new();
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository();
        await _repository.SaveLogsAsync(TestLogs.Entries(3), "Session_A");
        await _repository.SaveLogsAsync(TestLogs.Entries(2), "Session_B");
    }

    private HistoryViewModel CreateViewModel(string selectedSession)
    {
        var status = new StatusViewModel();
        var viewModel = new HistoryViewModel(
            _repository,
            TestServices.CreateStatistics(_repository),
            new LogExportService(new FakeTimeProvider(), _exportRoot.Path),
            _dialogs,
            _messenger,
            status,
            new PaginationViewModel(_repository, NullLogger<PaginationViewModel>.Instance),
            new EventGroupsViewModel(_repository, _messenger, status, NullLogger<EventGroupsViewModel>.Instance),
            new EventDetailsViewModel(_repository, new EventKnowledgeBase(), new FakeClipboardService(), status,
                NullLogger<EventDetailsViewModel>.Instance),
            NullLogger<HistoryViewModel>.Instance);

        viewModel.SelectedSession = SessionFilterOption.ForSession(selectedSession);
        return viewModel;
    }

    [Fact]
    public async Task DeleteSession_UserCancels_KeepsTheSession()
    {
        // Arrange
        _dialogs.Answer = false;
        using var viewModel = CreateViewModel("Session_A");

        // Act
        await viewModel.DeleteSessionCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(1, _dialogs.ConfirmationCount);
        Assert.Equal(3, (await _repository.GetSessionLogsAsync("Session_A", TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task DeleteSession_UserConfirms_DeletesOnlyThatSessionAndNotifies()
    {
        // Arrange
        _dialogs.Answer = true;
        using var viewModel = CreateViewModel("Session_A");
        var notified = false;
        _messenger.Register<HistoryChangedMessage>(this, (_, _) => notified = true);

        // Act
        await viewModel.DeleteSessionCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(["Session_B"], await _repository.GetSessionIdsAsync());
        Assert.True(notified);
        Assert.Equal(SessionFilterOption.AllSessions, viewModel.SelectedSession);
    }

    [Fact]
    public async Task ExportSession_Json_WritesOnlyTheSelectedSession()
    {
        // Arrange
        using var viewModel = CreateViewModel("Session_B");

        // Act
        await viewModel.ExportSessionCommand.ExecuteAsync("JSON");

        // Assert
        var file = Assert.Single(Directory.GetFiles(_exportRoot.Path, "*.json", SearchOption.AllDirectories));
        Assert.Equal("Session_B.json", Path.GetFileName(file));
        var json = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(2, document.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task RefreshRecordsStateAsync_EntriesStored_EnablesClearHistoryWhenActive()
    {
        // Arrange
        using var viewModel = CreateViewModel("Session_A");
        viewModel.IsActive = true;

        // Act
        await viewModel.RefreshRecordsStateAsync();

        // Assert
        Assert.True(viewModel.HasDatabaseRecords);
        Assert.True(viewModel.ClearHistoryCommand.CanExecute(null));
    }

    [Fact]
    public async Task ShowEvents_SelectedGroup_SwitchesToTheEntriesOfThatKind()
    {
        // Arrange: both sessions hold one kind of event ("Message n" differs only in the number).
        using var viewModel = CreateViewModel("Session_A");
        viewModel.IsGroupedView = true;
        await viewModel.Groups.LoadAsync(LogFilter.None);
        viewModel.Groups.SelectedGroup = Assert.Single(viewModel.Groups.Groups);

        // Act
        viewModel.Groups.ShowEventsCommand.Execute(null);
        await viewModel.Pagination.LoadLogsAsync();

        // Assert
        Assert.False(viewModel.IsGroupedView);
        Assert.True(viewModel.Pagination.IsFingerprintFilterActive);
        Assert.Equal(5, viewModel.Pagination.TotalRecords);
    }

    [Fact]
    public async Task SelectedLog_EntryInTheList_ShowsItsDetails()
    {
        // Arrange
        using var viewModel = CreateViewModel("Session_A");
        await viewModel.Pagination.LoadLogsAsync();
        var entry = viewModel.Pagination.CurrentPageLogs[0];

        // Act
        viewModel.Pagination.SelectedLog = entry;
        await WaitUntilAsync(() => viewModel.Details.Entry is not null);

        // Assert
        Assert.True(viewModel.Details.IsVisible);
        Assert.Equal(entry.Id, viewModel.Details.Entry?.Id);
    }

    // The selection starts the load without awaiting it (a property setter).
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        _exportRoot.Dispose();
        return ValueTask.CompletedTask;
    }
}
