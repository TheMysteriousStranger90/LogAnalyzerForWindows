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
    private readonly FakeEvtxImportService _import = new();
    private readonly WeakReferenceMessenger _messenger = new();
    private readonly TempDirectory _exportRoot = new();
    private readonly TempDirectory _settingsFolder = new();
    private SettingsService _settings = null!;
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository();
        _settings = CreateSettings();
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
            _settings,
            _import,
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

    [Fact]
    public async Task SaveFilterCommand_Name_StoresTheCurrentFiltersInTheSettings()
    {
        // Arrange
        _dialogs.TextAnswer = "Errors";
        using var viewModel = CreateViewModel("Session_A");
        viewModel.Pagination.SearchText = "message";
        viewModel.Pagination.FieldName = "TargetUserName";
        viewModel.Pagination.FieldValue = "admin";

        // Act
        await viewModel.SaveFilterCommand.ExecuteAsync(null);

        // Assert
        var saved = Assert.Single(CreateSettings().GetSettings().SavedFilters);
        Assert.Equal("Errors", saved.Name);
        Assert.Equal("message", saved.SearchText);
        Assert.Equal("admin", saved.FieldValue);
        Assert.Equal(saved, viewModel.SelectedSavedFilter);
    }

    [Fact]
    public async Task SelectedSavedFilter_Chosen_AppliesItsFilters()
    {
        // Arrange
        await _settings.SaveSavedFiltersAsync([new SavedFilter { Name = "Two", SearchText = "Message 2" }]);
        using var viewModel = CreateViewModel("Session_A");

        // Act
        viewModel.SelectedSavedFilter = viewModel.SavedFilters[0];
        await viewModel.Pagination.LoadLogsAsync();

        // Assert
        Assert.Equal("Message 2", viewModel.Pagination.SearchText);
        Assert.Equal(2, viewModel.Pagination.TotalRecords); // "Message 2" in both sessions
    }

    [Fact]
    public async Task ClearFilters_AfterApplyingASavedFilter_DeselectsItSoItCanBeAppliedAgain()
    {
        // Arrange
        await _settings.SaveSavedFiltersAsync([new SavedFilter { Name = "Two", SearchText = "Message 2" }]);
        using var viewModel = CreateViewModel("Session_A");
        viewModel.SelectedSavedFilter = viewModel.SavedFilters[0];

        // Act
        viewModel.Pagination.ClearFiltersCommand.Execute(null);

        // Assert
        Assert.Null(viewModel.SelectedSavedFilter);
        Assert.Null(viewModel.Pagination.SearchText);
    }

    [Fact]
    public async Task DeleteSavedFilterCommand_Selected_RemovesItFromTheSettings()
    {
        // Arrange
        await _settings.SaveSavedFiltersAsync([new SavedFilter { Name = "Old" }]);
        using var viewModel = CreateViewModel("Session_A");
        viewModel.SelectedSavedFilter = viewModel.SavedFilters[0];

        // Act
        await viewModel.DeleteSavedFilterCommand.ExecuteAsync(null);

        // Assert
        Assert.Empty(viewModel.SavedFilters);
        Assert.Empty(CreateSettings().GetSettings().SavedFilters);
    }

    [Fact]
    public async Task ImportEvtxCommand_FileChosen_ShowsTheImportedSession()
    {
        // Arrange: the fake import "stores" into the existing Session_B.
        _dialogs.PickedFile = @"C:\logs\server.evtx";
        _import.Result = new EvtxImportResult("Session_B", 2);
        using var viewModel = CreateViewModel("Session_A");
        viewModel.IsActive = true;
        await WaitUntilAsync(() => viewModel.AvailableSessions.Count == 3);

        // Act
        await viewModel.ImportEvtxCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(@"C:\logs\server.evtx", _import.ImportedPath);
        Assert.Equal(SessionFilterOption.ForSession("Session_B"), viewModel.SelectedSession);
        Assert.Equal(string.Empty, viewModel.ImportProgressText);
    }

    [Fact]
    public async Task ImportEvtxCommand_PickerCancelled_ImportsNothing()
    {
        // Arrange
        _dialogs.PickedFile = null;
        using var viewModel = CreateViewModel("Session_A");
        viewModel.IsActive = true;

        // Act
        await viewModel.ImportEvtxCommand.ExecuteAsync(null);

        // Assert
        Assert.Null(_import.ImportedPath);
    }

    [Fact]
    public async Task ImportEvtxCommand_InvalidFile_KeepsTheSelectionAndExplains()
    {
        // Arrange
        _dialogs.PickedFile = @"C:\logs\broken.evtx";
        _import.Error = new System.Diagnostics.Eventing.Reader.EventLogInvalidDataException("The data is invalid.");
        using var viewModel = CreateViewModel("Session_A");
        viewModel.IsActive = true;
        await WaitUntilAsync(() => viewModel.AvailableSessions.Count == 3);

        // Act
        await viewModel.ImportEvtxCommand.ExecuteAsync(null);

        // Assert
        Assert.NotEqual(SessionFilterOption.ForSession("Session_B"), viewModel.SelectedSession);
    }

    // The selection starts the load without awaiting it (a property setter).
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private SettingsService CreateSettings() => new(
        new FakeAutoStartTask(),
        NullLogger<SettingsService>.Instance,
        _settingsFolder.Combine("LocalAppData"),
        _settingsFolder.Combine("Documents", "settings.json"));

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        _exportRoot.Dispose();
        _settingsFolder.Dispose();
        return ValueTask.CompletedTask;
    }
}
