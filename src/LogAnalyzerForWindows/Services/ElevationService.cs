using Microsoft.Extensions.Logging;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Services;

[SupportedOSPlatform("windows")]
internal sealed partial class ElevationService(ILogger<ElevationService> logger) : IElevationService
{
    /// <summary>
    /// Passed to the elevated instance so it waits for this instance to release the single-instance mutex.
    /// </summary>
    internal const string AfterElevationArgument = "--after-elevation";

    private const int ErrorCancelled = 1223;

    public bool IsElevated { get; } = IsProcessElevated();

    public event EventHandler? ElevatedInstanceStarted;

    internal static bool IsProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public bool TryRestartElevated()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = true,
            Verb = "runas"
        };

        // ArgumentList quotes every argument, so paths with spaces survive the restart.
        foreach (var argument in Environment.GetCommandLineArgs().Skip(1))
        {
            if (!string.Equals(argument, AfterElevationArgument, StringComparison.OrdinalIgnoreCase))
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        startInfo.ArgumentList.Add(AfterElevationArgument);

        try
        {
            using var process = Process.Start(startInfo);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            LogElevationCancelled(logger);
            return false;
        }
        catch (Win32Exception ex)
        {
            LogElevationFailed(logger, ex);
            return false;
        }

        ElevatedInstanceStarted?.Invoke(this, EventArgs.Empty);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Elevation was cancelled in the UAC prompt")]
    private static partial void LogElevationCancelled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to restart elevated")]
    private static partial void LogElevationFailed(ILogger logger, Exception exception);
}
