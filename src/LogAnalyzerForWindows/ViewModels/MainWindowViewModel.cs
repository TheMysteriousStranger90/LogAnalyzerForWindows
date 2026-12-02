using Microsoft.Extensions.Logging;
using System.Data.Common;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Database;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.ViewModels.Messages;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// The main window: composes the sections and owns what spans them (database mode, settings, elevation, startup,
/// the periodic retention run).
/// </summary>
/// <remarks>Used from the UI thread.</remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class MainWindowViewModel(
    StatusViewModel status,
    MonitoringViewModel monitoring,
    HistoryViewModel history,
    ExportViewModel export,
    DashboardViewModel dashboard,
    SecurityDashboardViewModel security,
    IDatabaseInitializer databaseInitializer,
    IDatabaseMaintenanceService maintenanceService,
    ISettingsService settingsService,
    IElevationService elevationService,
    IDialogService dialogService,
    IMessenger messenger,
    IUiDispatcher dispatcher,
    TimeProvider timeProvider,
    Func<SettingsViewModel> settingsViewModelFactory,
    ILogger<MainWindowViewModel> logger) : ObservableObject, IDisposable
{
    /// <summary>Index of the Security tab in the main window's tab control.</summary>
    internal const int SecurityTabIndex = 2;

    /// <summary>The retention settings are applied this often while the application runs.</summary>
    internal static readonly TimeSpan RetentionInterval = TimeSpan.FromHours(6);

    private ITimer? _retentionTimer;

    public StatusViewModel Status { get; } = status;
    public MonitoringViewModel Monitoring { get; } = monitoring;
    public HistoryViewModel History { get; } = history;
    public ExportViewModel Export { get; } = export;
    public DashboardViewModel Dashboard { get; } = dashboard;
    public SecurityDashboardViewModel Security { get; } = security;

    /// <summary>The selected tab; the Security tab reads the Security log the first time it is shown.</summary>
    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; }

    partial void OnSelectedTabIndexChanged(int value)
    {
        if (value == SecurityTabIndex)
        {
            _ = Security.ActivateAsync();
        }
    }

    /// <summary>
    /// Gets a value indicating whether the application runs with administrator rights (required for the Security log).
    /// </summary>
    public bool IsElevated => elevationService.IsElevated;

    /// <summary>
    /// Shows the stored history instead of real-time monitoring.
    /// </summary>
    [ObservableProperty]
    public partial bool UseDatabaseMode { get; set; }

    partial void OnUseDatabaseModeChanged(bool value)
    {
        Monitoring.IsDatabaseModeActive = value;
        History.IsActive = value;
    }

    /// <summary>
    /// Prepares the database and loads the initial data. Called once when the window is created.
    /// </summary>
    public async Task InitializeAsync()
    {
        Status.IsBusy = true;
        Status.Message = "Initializing...";

        try
        {
            var isNewDatabase = await databaseInitializer.InitializeAsync();
            await ChooseInitialRetentionAsync(isNewDatabase);
            var deleted = await ApplyRetentionAsync();
            await History.RefreshRecordsStateAsync();
            await Monitoring.LoadLogSourcesAsync();
            await Dashboard.ReloadAllAsync();

            Status.Message = deleted > 0 ? $"Ready. {DescribeRetention(deleted)}" : "Ready";

            // Timer callbacks arrive on a thread-pool thread.
            _retentionTimer = timeProvider.CreateTimer(
                _ => dispatcher.Post(() => _ = RunScheduledRetentionAsync()),
                state: null,
                RetentionInterval,
                RetentionInterval);
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException)
        {
            LogInitializationFailed(logger, ex);
            Status.Message = $"Initialization failed: {ex.Message}";
        }
        finally
        {
            Status.IsBusy = false;
        }
    }

    /// <summary>
    /// The first start with retention support picks the limits once: defaults for a new database,
    /// none for an existing history (an update must not delete history the user did not choose to delete).
    /// </summary>
    private async Task ChooseInitialRetentionAsync(bool isNewDatabase)
    {
        if (settingsService.GetSettings().Retention is not null)
        {
            return;
        }

        var retention = RetentionSettings.ForFirstRun(isNewDatabase);
        try
        {
            await settingsService.SaveRetentionAsync(retention);
            LogInitialRetention(logger, retention.KeepDays, retention.MaxDatabaseSizeMb, isNewDatabase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not saved: retention stays unset, which means no limits; the choice is made again at the next start.
            LogRetentionFailed(logger, ex);
        }
    }

    /// <summary>
    /// Applies the retention settings; after a deletion the sections reload their data.
    /// </summary>
    /// <returns>The number of deleted entries.</returns>
    private async Task<int> ApplyRetentionAsync()
    {
        try
        {
            var retention = settingsService.GetSettings().Retention ?? RetentionSettings.KeepEverything();
            var result = await maintenanceService.ApplyRetentionAsync(retention);
            if (result.Deleted > 0)
            {
                messenger.Send(new HistoryChangedMessage());
            }

            return result.Deleted;
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException)
        {
            // Retention is housekeeping: a failure must not stop the application; it runs again later.
            LogRetentionFailed(logger, ex);
            return 0;
        }
    }

    private async Task RunScheduledRetentionAsync()
    {
        var deleted = await ApplyRetentionAsync();
        if (deleted > 0)
        {
            Status.Message = DescribeRetention(deleted);
        }
    }

    private static string DescribeRetention(int deleted) =>
        $"Removed {deleted} old entries from the history (retention settings).";

    public void Dispose()
    {
        _retentionTimer?.Dispose();
        _retentionTimer = null;
    }

    [RelayCommand]
    private Task OpenSettingsAsync() => dialogService.ShowSettingsDialogAsync(settingsViewModelFactory());

    private bool CanRestartAsAdministrator() => !IsElevated;

    [RelayCommand(CanExecute = nameof(CanRestartAsAdministrator))]
    private void RestartAsAdministrator()
    {
        Monitoring.StopIfRunning();

        // On success the application shuts down (App handles ElevatedInstanceStarted).
        if (!elevationService.TryRestartElevated())
        {
            Status.Message = "Restart as administrator was cancelled.";
        }
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Retention chosen: keep {KeepDays} days, at most {MaxSizeMb} MB (0 = no limit; new database: {IsNewDatabase})")]
    private static partial void LogInitialRetention(ILogger logger, int keepDays, int maxSizeMb, bool isNewDatabase);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Applying the retention settings failed")]
    private static partial void LogRetentionFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Initialization failed")]
    private static partial void LogInitializationFailed(ILogger logger, Exception exception);
}
