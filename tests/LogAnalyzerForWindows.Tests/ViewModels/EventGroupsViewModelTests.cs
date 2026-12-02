using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Tests.Infrastructure;
using LogAnalyzerForWindows.ViewModels;
using LogAnalyzerForWindows.ViewModels.Messages;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class EventGroupsViewModelTests : IAsyncLifetime
{
    private readonly WeakReferenceMessenger _messenger = new();
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository();
        await _repository.SaveLogsAsync(
            [
                TestLogs.Entry(1, message: "Disk failed 5", eventId: 7),
                TestLogs.Entry(2, message: "Service stopped", eventId: 7036)
            ],
            "Session_A",
            TestContext.Current.CancellationToken);
    }

    private EventGroupsViewModel CreateViewModel() =>
        new(_repository, _messenger, new StatusViewModel(), NullLogger<EventGroupsViewModel>.Instance);

    [Fact]
    public async Task MuteCommand_SelectedGroup_HidesItAndNotifies()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync(new LogFilter { IncludeMuted = false });
        viewModel.SelectedGroup = viewModel.Groups.Single(g => g.EventId == 7);
        EventTypeMarkChangedMessage? received = null;
        _messenger.Register<EventTypeMarkChangedMessage>(this, (_, m) => received = m);

        // Act
        await viewModel.MuteCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(7036, Assert.Single(viewModel.Groups).EventId);
        Assert.Equal(EventTypeMark.Muted, received?.Mark);
        Assert.Null(viewModel.SelectedGroup);
    }

    [Fact]
    public async Task MarkKnownCommand_SelectedGroup_KeepsItSelectedAndShowsKnown()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync(LogFilter.None);
        viewModel.SelectedGroup = viewModel.Groups.Single(g => g.EventId == 7);

        // Act
        await viewModel.MarkKnownCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal("Known", viewModel.SelectedGroup?.Status);
        Assert.False(viewModel.MarkKnownCommand.CanExecute(null));
        Assert.True(viewModel.ClearMarkCommand.CanExecute(null));
    }

    [Fact]
    public async Task ShowEventsCommand_SelectedGroup_RaisesItsFingerprint()
    {
        // Arrange
        var viewModel = CreateViewModel();
        await viewModel.LoadAsync(LogFilter.None);
        var group = viewModel.Groups[0];
        viewModel.SelectedGroup = group;
        string? requested = null;
        viewModel.ShowEventsRequested += (_, fingerprint) => requested = fingerprint;

        // Act
        viewModel.ShowEventsCommand.Execute(null);

        // Assert
        Assert.Equal(group.Fingerprint, requested);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }
}
