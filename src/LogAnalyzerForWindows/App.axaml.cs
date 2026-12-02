using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Database;
using LogAnalyzerForWindows.Database.Repositories;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.ViewModels;
using LogAnalyzerForWindows.Views;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

namespace LogAnalyzerForWindows;

internal sealed partial class App : Application
{
    private IServiceProvider? _serviceProvider;
    private bool _isShuttingDown;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var logger = _serviceProvider.GetRequiredService<ILogger<App>>();
        var status = _serviceProvider.GetRequiredService<StatusViewModel>();

        // An exception that escapes a UI handler or an async command is logged and reported instead of ending the app.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            LogUnhandledUiException(logger, e.Exception);
            status.IsBusy = false;
            status.Message = $"Unexpected error: {e.Exception.Message} (details in {AppLogging.LogDirectory})";
            e.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainViewModel = _serviceProvider.GetRequiredService<MainWindowViewModel>();
            var settingsService = _serviceProvider.GetRequiredService<ISettingsService>();
            var trayService = _serviceProvider.GetRequiredService<ITrayIconService>();
            var settings = settingsService.GetGeneralSettings();

            var mainWindow = new MainWindow
            {
                DataContext = mainViewModel
            };

            mainWindow.Width = 1200;
            mainWindow.Height = 800;
            mainWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            trayService.Initialize(mainWindow);
            trayService.ExitRequested += () =>
            {
                _isShuttingDown = true;
                desktop.Shutdown();
            };

            // The elevated instance waits for this one to release the single-instance mutex.
            var elevationService = _serviceProvider.GetRequiredService<IElevationService>();
            elevationService.ElevatedInstanceStarted += (_, _) =>
            {
                _isShuttingDown = true;
                desktop.Shutdown();
            };

            if (settings.MinimizeToTray)
            {
                mainWindow.Closing += (sender, e) =>
                {
                    if (sender is Window && !_isShuttingDown)
                    {
                        e.Cancel = true;
                        trayService.MinimizeToTray();
                    }
                };
            }

            desktop.MainWindow = mainWindow;

            Program.SingleInstance?.StartListeningForActivation(() =>
            {
                Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => { trayService.ShowWindow(); });
            });

            if (settings.StartMinimized && settings.MinimizeToTray)
            {
                mainWindow.Opened += OnMainWindowOpenedForMinimize;

                void OnMainWindowOpenedForMinimize(object? s, EventArgs args)
                {
                    mainWindow.Opened -= OnMainWindowOpenedForMinimize;

                    Avalonia.Threading.Dispatcher.UIThread.Post(() => { trayService.MinimizeToTray(); },
                        Avalonia.Threading.DispatcherPriority.Background);
                }
            }

            desktop.ShutdownRequested += OnShutdownRequested;
            desktop.Exit += OnExit;

            _ = mainViewModel.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // Serilog's static logger is created in Program.Main and flushed there on exit.
        services.AddLogging(builder => builder.ClearProviders().AddSerilog(dispose: false));
        services.AddSingleton(TimeProvider.System);
        services.AddHybridCache();

        services.AddDbContextFactory<LogAnalyzerDbContext>(options =>
        {
            options.UseSqlite(DbContextConfig.ConnectionString);
            options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        });

        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<IElevationService, ElevationService>();
        services.AddSingleton<ILegacyAutoStartTask, LegacyScheduledTask>();
        services.AddSingleton<IAutoStartTask, RegistryAutoStart>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<ILogRepository, LogRepository>();
        services.AddSingleton<ILogStatisticsService, LogStatisticsService>();
        services.AddSingleton<IDatabaseMaintenanceService, DatabaseMaintenanceService>();
        services.AddSingleton<IEvtxImportService, EvtxImportService>();
        services.AddSingleton<ISecurityAuditService, SecurityAuditService>();
        services.AddSingleton<ILogMonitor, LogMonitor>();
        services.AddSingleton<ITrayIconService, TrayIconService>();
        services.AddSingleton<ILogExportService, LogExportService>();

        services.AddTransient<IDialogService, DialogService>();
        services.AddTransient<IClipboardService, ClipboardService>();
        services.AddSingleton<IEventKnowledgeBase, EventKnowledgeBase>();
        services.AddTransient<IEmailService, EmailService>();
        services.AddTransient<IFileSystemService, FileSystemService>();

        // UI plumbing for view models: background callbacks and messages between sections.
        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.AddSingleton<IMessenger>(WeakReferenceMessenger.Default);

        // One instance of each section for the lifetime of the main window.
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<StatusViewModel>();
        services.AddSingleton<MonitoringViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<ExportViewModel>();
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<SecurityDashboardViewModel>();
        services.AddTransient<PaginationViewModel>();
        services.AddTransient<EventGroupsViewModel>();
        services.AddTransient<EventDetailsViewModel>();

        // A fresh settings view model each time the dialog opens.
        services.AddTransient<SettingsViewModel>();
        services.AddSingleton<Func<SettingsViewModel>>(sp => sp.GetRequiredService<SettingsViewModel>);
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e)
    {
        _isShuttingDown = true;
    }

    /// <summary>
    /// Exit is raised for every way the application ends (last window closed, tray Exit, OS shutdown),
    /// unlike ShutdownRequested. Disposing the provider disposes the view models and stops monitoring.
    /// </summary>
    private void OnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        _isShuttingDown = true;

        if (_serviceProvider is IDisposable disposable)
        {
            disposable.Dispose();
            _serviceProvider = null;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception on the UI thread")]
    private static partial void LogUnhandledUiException(Microsoft.Extensions.Logging.ILogger logger, Exception exception);
}
