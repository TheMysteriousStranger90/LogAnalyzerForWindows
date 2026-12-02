using Serilog;
using Serilog.Events;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// The application log: a daily rolling file in <c>%LOCALAPPDATA%\AzioEventLogAnalyzer\logs</c>.
/// Created in <c>Program.Main</c> before anything else, so start-up failures are logged too.
/// </summary>
/// <remarks>
/// Never log secrets (SMTP password) or personal data (email addresses) at Information or above.
/// </remarks>
internal static class AppLogging
{
    private const long MaxFileSizeBytes = 10 * 1024 * 1024;
    private const int RetainedFileCount = 14;

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AzioEventLogAnalyzer",
        "logs");

    public static Serilog.ILogger CreateLogger()
    {
        var configuration = new LoggerConfiguration()
#if DEBUG
            .MinimumLevel.Debug()
#else
            .MinimumLevel.Information()
#endif
            // EF Core logs every SQL command at Information.
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(LogDirectory, "app-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: RetainedFileCount,
                fileSizeLimitBytes: MaxFileSizeBytes,
                rollOnFileSizeLimit: true,
                // A second instance (single-instance check, elevated restart) writes to the same file.
                shared: true,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture,
                outputTemplate:
                "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");

        return configuration.CreateLogger();
    }
}
