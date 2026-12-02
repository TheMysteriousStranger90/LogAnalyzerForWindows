using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using LogAnalyzerForWindows.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class MonitoringViewModelTests : IAsyncLifetime
{
    private readonly FakeLogMonitor _monitor = new();
    private readonly StatusViewModel _status = new();
    private readonly TempDirectory _exportRoot = new();
    private TempSqliteDatabase _database = null!;

    public async ValueTask InitializeAsync() => _database = await TempSqliteDatabase.CreateMigratedAsync();

    private MonitoringViewModel CreateViewModel(bool isElevated = true)
    {
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero));
        var repository = _database.CreateRepository(timeProvider);

        return new MonitoringViewModel(
            _monitor,
            repository,
            TestServices.CreateStatistics(repository),
            new LogExportService(timeProvider, _exportRoot.Path),
            new FakeElevationService(isElevated),
            new InlineUiDispatcher(),
            new WeakReferenceMessenger(),
            _status,
            NullLoggerFactory.Instance,
            timeProvider);
    }

    [Fact]
    public async Task Start_OverlappingBatches_SavesEachRecordOnceAndExportsIt()
    {
        // Arrange
        using var viewModel = CreateViewModel();
        viewModel.SelectedLogSource = "System";
        viewModel.StartCommand.Execute(null);

        // Act: the history read and the subscription can deliver the same record twice.
        _monitor.Raise([TestLogs.Entry(1), TestLogs.Entry(2), TestLogs.Entry(3)]);
        _monitor.Raise([TestLogs.Entry(2), TestLogs.Entry(3), TestLogs.Entry(4)]);
        await viewModel.SaveLogsCommand.ExecuteAsync("JSON");

        // Assert
        Assert.Equal(4, viewModel.UniqueLogCount);
        Assert.Equal(4, viewModel.OutputLines.Count);

        var exported = Directory.GetFiles(_exportRoot.Path, "*.json", SearchOption.AllDirectories);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Assert.Single(exported), TestContext.Current.CancellationToken));
        Assert.Equal(
            [1L, 2L, 3L, 4L],
            document.RootElement.EnumerateArray().Select(e => e.GetProperty("RecordId").GetInt64()));
    }

    [Fact]
    public void Start_SelectedLog_MonitorsTheSelectedLevelAndPeriod()
    {
        // Arrange
        using var viewModel = CreateViewModel();
        viewModel.SelectedLogSource = "Application";
        viewModel.SelectedLogLevel = "Warning";

        // Act
        viewModel.StartCommand.Execute(null);

        // Assert
        Assert.True(viewModel.IsMonitoring);
        Assert.NotNull(_monitor.Reader);
        Assert.False(viewModel.StartCommand.CanExecute(null));
        Assert.True(viewModel.StopCommand.CanExecute(null));
    }

    [Fact]
    public void Start_SecurityLogWithoutAdministratorRights_DoesNotStartAndExplainsWhy()
    {
        // Arrange
        using var viewModel = CreateViewModel(isElevated: false);
        viewModel.SelectedLogSource = "Security";

        // Act
        viewModel.StartCommand.Execute(null);

        // Assert
        Assert.False(_monitor.IsMonitoring);
        Assert.Contains("administrator", _status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MonitoringFailed_ThenStopped_ShowsTheReason()
    {
        // Arrange
        using var viewModel = CreateViewModel();
        viewModel.SelectedLogSource = "System";
        viewModel.StartCommand.Execute(null);

        // Act
        _monitor.Fail("Access denied");
        _monitor.StopMonitoring();

        // Assert
        Assert.False(viewModel.IsMonitoring);
        Assert.Equal("Monitoring stopped: Access denied", _status.Message);
    }

    [Fact]
    public void SelectedLogSource_Security_OffersAuditLevels()
    {
        // Arrange
        using var viewModel = CreateViewModel();

        // Act
        viewModel.SelectedLogSource = "Security";

        // Assert
        Assert.Equal(["AuditSuccess", "AuditFailure"], viewModel.LogLevels);
        Assert.Equal("AuditSuccess", viewModel.SelectedLogLevel);
    }

    [Fact]
    public async Task Start_MutedAndNewKindsOfEvents_HidesMutedAndMarksNew()
    {
        // Arrange: one kind recorded earlier, one muted, one never seen.
        var known = Typed(TestLogs.Entry(1, message: "Disk failed 5", eventId: 7));
        var muted = Typed(TestLogs.Entry(2, message: "Noise", eventId: 8));
        var unseen = Typed(TestLogs.Entry(3, message: "Something new", eventId: 9));
        var repository = _database.CreateRepository();
        await repository.SaveLogsAsync([known, muted], "Session_Earlier", TestContext.Current.CancellationToken);
        await repository.SetEventTypeMarkAsync(muted.Fingerprint!, EventTypeMark.Muted, TestContext.Current.CancellationToken);

        using var viewModel = CreateViewModel();
        viewModel.SelectedLogSource = "System";
        viewModel.StartCommand.Execute(null);

        // Act
        _monitor.Raise([known with { RecordId = 11 }, muted with { RecordId = 12 }, unseen]);
        await viewModel.WaitForPendingWorkAsync();

        // Assert
        Assert.Equal(3, viewModel.UniqueLogCount);
        Assert.Equal(2, viewModel.OutputLines.Count);
        Assert.DoesNotContain("[NEW]", viewModel.OutputLines[0], StringComparison.Ordinal);
        Assert.StartsWith("[NEW] ", viewModel.OutputLines[1], StringComparison.Ordinal);
        Assert.Contains("new kinds: 1", _status.Message, StringComparison.Ordinal);
        Assert.Contains("muted: 1", _status.Message, StringComparison.Ordinal);
    }

    // The reader sets the fingerprint; test entries get it here.
    private static LogEntry Typed(LogEntry entry) =>
        entry with { Fingerprint = EventFingerprint.Compute(entry.LogName, entry.Source, entry.EventId, entry.Message) };

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        _exportRoot.Dispose();
        return ValueTask.CompletedTask;
    }
}
