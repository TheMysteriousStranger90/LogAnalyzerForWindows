using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using LogAnalyzerForWindows.ViewModels;
using LogAnalyzerForWindows.ViewModels.Messages;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.ViewModels;

public sealed class SettingsViewModelTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero));
    private readonly TempDirectory _settingsFolder = new();
    private readonly WeakReferenceMessenger _messenger = new();
    private TempSqliteDatabase _database = null!;
    private DatabaseMaintenanceService _maintenance = null!;

    public async ValueTask InitializeAsync()
    {
        _database = await TempSqliteDatabase.CreateMigratedAsync();
        var repository = _database.CreateRepository(_time);
        await repository.SaveLogsAsync(
            [TestLogs.Entry(1, timestamp: new DateTime(2026, 1, 1)), TestLogs.Entry(2, timestamp: new DateTime(2026, 3, 1))],
            "Session_A",
            TestContext.Current.CancellationToken);

        _maintenance = new DatabaseMaintenanceService(
            _database.Factory, TestServices.CreateStatistics(repository), _time,
            NullLogger<DatabaseMaintenanceService>.Instance);
    }

    private SettingsService CreateSettings() => new(
        new FakeAutoStartTask(),
        NullLogger<SettingsService>.Instance,
        _settingsFolder.Combine("LocalAppData"),
        _settingsFolder.Combine("Documents", "settings.json"));

    private SettingsViewModel CreateViewModel(SettingsService settings) =>
        new(settings, new NoEmailService(), _maintenance, _messenger);

    [Fact]
    public async Task ApplyRetentionNowCommand_ValuesOnScreen_DeletesOldEntriesAndNotifies()
    {
        // Arrange
        var viewModel = CreateViewModel(CreateSettings());
        viewModel.KeepDays = 30; // not saved: "Apply now" uses what is shown
        var notified = false;
        _messenger.Register<HistoryChangedMessage>(this, (_, _) => notified = true);

        // Act
        await viewModel.ApplyRetentionNowCommand.ExecuteAsync(null);

        // Assert
        Assert.True(notified);
        Assert.StartsWith("Deleted 1 old entries.", viewModel.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveCommand_RetentionValues_AreStored()
    {
        // Arrange
        var viewModel = CreateViewModel(CreateSettings());
        viewModel.KeepDays = 7;
        viewModel.MaxDatabaseSizeMb = 0;

        // Act
        await viewModel.SaveCommand.ExecuteAsync(null);

        // Assert
        var retention = CreateSettings().GetSettings().Retention;
        Assert.Equal(7, retention?.KeepDays);
        Assert.Equal(0, retention?.MaxDatabaseSizeMb);
    }

    [Fact]
    public void Constructor_RetentionNotChosenYet_ShowsNoLimits()
    {
        // Act
        var viewModel = CreateViewModel(CreateSettings());

        // Assert
        Assert.Equal(0, viewModel.KeepDays);
        Assert.Equal(0, viewModel.MaxDatabaseSizeMb);
    }

    [Fact]
    public void ResetToDefaultCommand_Any_SetsTheDefaultLimits()
    {
        // Arrange
        var viewModel = CreateViewModel(CreateSettings());

        // Act
        viewModel.ResetToDefaultCommand.Execute(null);

        // Assert
        Assert.Equal(RetentionSettings.DefaultKeepDays, viewModel.KeepDays);
        Assert.Equal(RetentionSettings.DefaultMaxDatabaseSizeMb, viewModel.MaxDatabaseSizeMb);
    }

    public ValueTask DisposeAsync()
    {
        _maintenance.Dispose();
        _database.Dispose();
        _settingsFolder.Dispose();
        return ValueTask.CompletedTask;
    }

    private sealed class NoEmailService : IEmailService
    {
        public Task SendEmailAsync(
            string recipientName,
            string recipientEmail,
            string subject,
            string body,
            string attachmentPath,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
