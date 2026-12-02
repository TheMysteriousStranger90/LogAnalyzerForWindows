using System.ComponentModel;
using System.Diagnostics;
using LogAnalyzerForWindows.Interfaces;
using Microsoft.Extensions.Logging;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Auto-start as a Task Scheduler task that runs on logon (managed with schtasks.exe).
/// </summary>
internal sealed partial class ScheduledTaskAutoStart(
    IElevationService elevationService,
    ILogger<ScheduledTaskAutoStart> logger) : IAutoStartTask
{
    private const string TaskName = "AzioEventLogAnalyzer";
    private const int SchtasksNotFoundExitCode = 1;
    private static readonly TimeSpan SchtasksTimeout = TimeSpan.FromSeconds(10);

    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var exitCode = await RunSchtasksAsync(["/Query", "/TN", TaskName], cancellationToken).ConfigureAwait(false);
            return exitCode == 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or OperationCanceledException)
        {
            LogCheckFailed(logger, ex);
            return false;
        }
    }

    public async Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        try
        {
            if (enabled)
            {
                await CreateTaskAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await DeleteTaskAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or OperationCanceledException)
        {
            LogUpdateFailed(logger, ex);
            throw new InvalidOperationException($"Failed to update auto-start: {ex.Message}", ex);
        }
    }

    private async Task CreateTaskAsync(CancellationToken cancellationToken)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            throw new InvalidOperationException("Cannot determine executable path");
        }

        // HIGHEST needs administrator rights. Without them the task starts the app with the user's rights.
        var runLevel = elevationService.IsElevated ? "HIGHEST" : "LIMITED";

        string[] arguments =
        [
            "/Create", "/TN", TaskName,
            "/TR", $"\"{exePath}\"",
            "/SC", "ONLOGON",
            "/RL", runLevel,
            "/DELAY", "0000:30",
            "/F"
        ];

        var exitCode = await RunSchtasksAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"schtasks.exe failed with exit code {exitCode}.");
        }

        LogTaskCreated(logger, TaskName, runLevel);
    }

    private async Task DeleteTaskAsync(CancellationToken cancellationToken)
    {
        var exitCode = await RunSchtasksAsync(["/Delete", "/TN", TaskName, "/F"], cancellationToken).ConfigureAwait(false);

        switch (exitCode)
        {
            case 0:
                LogTaskDeleted(logger, TaskName);
                break;
            case SchtasksNotFoundExitCode:
                // The task did not exist: nothing to delete.
                break;
            default:
                throw new InvalidOperationException($"schtasks.exe failed with exit code {exitCode}.");
        }
    }

    /// <returns>The exit code of schtasks.exe.</returns>
    private async Task<int> RunSchtasksAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // ArgumentList quotes each argument; no manual escaping of paths with spaces.
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Failed to start schtasks.exe");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SchtasksTimeout);

        var output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
        var error = await process.StandardError.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
        await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            LogSchtasksFailed(logger, process.ExitCode, output, error);
        }

        return process.ExitCode;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking the auto-start task failed")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Updating the auto-start task failed")]
    private static partial void LogUpdateFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-start task {TaskName} created (run level {RunLevel})")]
    private static partial void LogTaskCreated(ILogger logger, string taskName, string runLevel);

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-start task {TaskName} deleted")]
    private static partial void LogTaskDeleted(ILogger logger, string taskName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "schtasks exited with {ExitCode}. Output: {Output} Error: {Error}")]
    private static partial void LogSchtasksFailed(ILogger logger, int exitCode, string output, string error);
}
