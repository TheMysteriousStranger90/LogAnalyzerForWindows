using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using LogAnalyzerForWindows.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class EventDetailsViewModelTests : IAsyncLifetime
{
    private const string Xml = """<Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event"><System /></Event>""";

    private readonly FakeClipboardService _clipboard = new();
    private TempSqliteDatabase _database = null!;
    private LogRepository _repository = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        _repository = _database.CreateRepository();
    }

    private EventDetailsViewModel CreateViewModel() =>
        new(_repository, new EventKnowledgeBase(), _clipboard, new StatusViewModel(), NullLogger<EventDetailsViewModel>.Instance);

    private async Task<int> StoreAsync(LogEntry entry)
    {
        await _repository.SaveLogsAsync([entry], "Session_A", Ct);
        await using var context = await _database.Factory.CreateDbContextAsync(Ct);
        return await context.LogEntries.MaxAsync(e => e.Id, Ct);
    }

    [Fact]
    public async Task ShowAsync_StoredEntryWithXml_ShowsFieldsXmlAndHelp()
    {
        // Arrange
        var id = await StoreAsync(TestLogs.Entry(1, message: "The X service terminated unexpectedly.", eventId: 7031,
            source: "Service Control Manager") with
        {
            Xml = Xml,
            EventDataJson = """{"param1":"X","param2":"1"}"""
        });
        var viewModel = CreateViewModel();

        // Act
        await viewModel.ShowAsync(id);

        // Assert
        Assert.True(viewModel.IsVisible);
        Assert.Equal("The X service terminated unexpectedly.", viewModel.General.Single(f => f.Name == "Message").Value);
        Assert.Equal(["param1", "param2"], viewModel.Fields.Select(f => f.Name));
        Assert.Contains("<System />", viewModel.Xml, StringComparison.Ordinal);
        Assert.Equal("High", viewModel.Help?.Severity);
    }

    [Fact]
    public async Task CopyXmlCommand_EntryWithXml_CopiesItToTheClipboard()
    {
        // Arrange
        var id = await StoreAsync(TestLogs.Entry(1) with { Xml = Xml });
        var viewModel = CreateViewModel();
        await viewModel.ShowAsync(id);

        // Act
        await viewModel.CopyXmlCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(viewModel.Xml, _clipboard.Text);
        Assert.Contains("<System />", _clipboard.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowAsync_EntryStoredByOlderVersion_HasNoXmlFieldsOrHelp()
    {
        // Arrange
        var id = await StoreAsync(TestLogs.Entry(1, source: "Some Application"));
        var viewModel = CreateViewModel();

        // Act
        await viewModel.ShowAsync(id);

        // Assert
        Assert.False(viewModel.HasXml);
        Assert.False(viewModel.CopyXmlCommand.CanExecute(null));
        Assert.False(viewModel.HasFields);
        Assert.False(viewModel.HasHelp);
        Assert.Contains("Some Application 1000", viewModel.HelpMissingText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Close_ThenShowAnotherEntry_OpensThePanelAgain()
    {
        // Arrange
        var first = await StoreAsync(TestLogs.Entry(1));
        var second = await StoreAsync(TestLogs.Entry(2));
        var viewModel = CreateViewModel();
        await viewModel.ShowAsync(first);

        // Act
        viewModel.CloseCommand.Execute(null);
        var hiddenAfterClose = !viewModel.IsVisible;
        await viewModel.ShowAsync(second);

        // Assert
        Assert.True(hiddenAfterClose);
        Assert.True(viewModel.IsVisible);
    }

    [Fact]
    public async Task ShowAsync_NoSelection_HidesThePanel()
    {
        // Arrange
        var id = await StoreAsync(TestLogs.Entry(1));
        var viewModel = CreateViewModel();
        await viewModel.ShowAsync(id);

        // Act
        await viewModel.ShowAsync(null);

        // Assert
        Assert.False(viewModel.IsVisible);
        Assert.Empty(viewModel.General);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }
}
