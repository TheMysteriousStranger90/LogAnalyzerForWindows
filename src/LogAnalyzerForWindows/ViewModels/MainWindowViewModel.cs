using Microsoft.Extensions.Logging;
using System.Data.Common;
using System.Runtime.Versioning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LogAnalyzerForWindows.Database;
using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// The main window: composes the sections and owns what spans them (database mode, settings, elevation, startup).
/// </summary>
/// <remarks>Used from the UI thread.</remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class MainWindowViewModel(
    StatusViewModel status,
    MonitoringViewModel monitoring,
    HistoryViewModel history,
    ExportViewModel export,
    DashboardViewModel dashboard,
    IDatabaseInitializer databaseInitializer,
    IElevationService elevationService,
    IDialogService dialogService,
    Func<SettingsViewModel> settingsViewModelFactory,
    ILogger<MainWindowViewModel> logger) : ObservableObject
{
    public StatusViewModel Status { get; } = status;
    public MonitoringViewModel Monitoring { get; } = monitoring;
    public HistoryViewModel History { get; } = history;
    public ExportViewModel Export { get; } = export;
    public DashboardViewModel Dashboard { get; } = dashboard;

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
            await databaseInitializer.InitializeAsync();
            await History.RefreshRecordsStateAsync();
            await Monitoring.LoadLogSourcesAsync();
            await Dashboard.ReloadAllAsync();

            Status.Message = "Ready";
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Initialization failed")]
    private static partial void LogInitializationFailed(ILogger logger, Exception exception);
}
