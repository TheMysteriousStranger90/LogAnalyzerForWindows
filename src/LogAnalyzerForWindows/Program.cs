using System.Runtime.Versioning;
using Avalonia;
using LogAnalyzerForWindows.Services;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Extensions.Logging;

[assembly: SupportedOSPlatform("windows")]

namespace LogAnalyzerForWindows;

internal sealed partial class Program
{
    /// <summary>
    /// How long an elevated instance waits for the instance that started it to exit.
    /// </summary>
    private static readonly TimeSpan ElevatedRestartWait = TimeSpan.FromSeconds(15);

    public static SingleInstanceService? SingleInstance { get; private set; }

    /// <remarks>
    /// The application starts with the user's rights (app.manifest: asInvoker). Administrator rights are requested
    /// on demand from the UI. The old "--no-elevate" argument is accepted and ignored for compatibility.
    /// </remarks>
    [STAThread]
    public static void Main(string[] args)
    {
        // The log exists before anything else, so start-up failures are recorded too.
        Log.Logger = AppLogging.CreateLogger();
        using var loggerFactory = new SerilogLoggerFactory(Log.Logger);
        var logger = loggerFactory.CreateLogger<Program>();

        RegisterGlobalExceptionHandlers(logger);

        var isElevatedRestart = args.Contains(ElevationService.AfterElevationArgument, StringComparer.OrdinalIgnoreCase);
        LogStarting(logger, Environment.ProcessId, isElevatedRestart);

        SingleInstance = new SingleInstanceService(loggerFactory.CreateLogger<SingleInstanceService>());

        try
        {
            if (!SingleInstance.TryStart(isElevatedRestart ? ElevatedRestartWait : TimeSpan.Zero))
            {
                return;
            }

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            LogExited(logger);
        }
        finally
        {
            SingleInstance.Dispose();
            Log.CloseAndFlush();
        }
    }

    /// <summary>
    /// Last-resort handlers for exceptions outside the UI thread. UI-thread exceptions are handled in <see cref="App"/>.
    /// </summary>
    private static void RegisterGlobalExceptionHandlers(Microsoft.Extensions.Logging.ILogger logger)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            LogUnhandledException(logger, e.ExceptionObject as Exception, e.IsTerminating);

            if (e.IsTerminating)
            {
                Log.CloseAndFlush();
            }
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogUnobservedTaskException(logger, e.Exception);
            e.SetObserved();
        };
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting (PID {ProcessId}, elevated restart: {IsElevatedRestart})")]
    private static partial void LogStarting(Microsoft.Extensions.Logging.ILogger logger, int processId, bool isElevatedRestart);

    [LoggerMessage(Level = LogLevel.Information, Message = "Exited")]
    private static partial void LogExited(Microsoft.Extensions.Logging.ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled exception (terminating: {IsTerminating})")]
    private static partial void LogUnhandledException(Microsoft.Extensions.Logging.ILogger logger, Exception? exception, bool isTerminating);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unobserved task exception")]
    private static partial void LogUnobservedTaskException(Microsoft.Extensions.Logging.ILogger logger, Exception exception);
}
