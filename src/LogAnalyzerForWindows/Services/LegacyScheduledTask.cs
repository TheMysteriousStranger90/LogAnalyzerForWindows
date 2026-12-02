using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// The logon task of versions before 1.6 (Task Scheduler, managed with schtasks.exe).
/// Creating such a task needs administrator rights, so auto-start now uses the Run registry key; this class only
/// finds and removes the old task.
/// </summary>
internal sealed partial class LegacyScheduledTask(ILogger<LegacyScheduledTask> logger) : ILegacyAutoStartTask
{
    internal const string TaskName = "AzioEventLogAnalyzer";
    private static readonly TimeSpan SchtasksTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The console (OEM) code page schtasks.exe writes in, e.g. 866 on Russian Windows; reading it as UTF-8
    /// turns localized messages into garbage.
    /// </summary>
    internal static readonly Encoding ConsoleEncoding = CreateConsoleEncoding();

    public async Task<bool> ExistsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var (exitCode, _, _) = await RunSchtasksAsync(["/Query", "/TN", TaskName], cancellationToken).ConfigureAwait(false);
            return exitCode == 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or OperationCanceledException)
        {
            LogCheckFailed(logger, ex);
            return false;
        }
    }

    public async Task<bool> TryRemoveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            // schtasks returns 1 both for "not found" and "access denied": check the result instead.
            var (exitCode, output, error) = await RunSchtasksAsync(["/Delete", "/TN", TaskName, "/F"], cancellationToken)
                .ConfigureAwait(false);
            var removed = !await ExistsAsync(cancellationToken).ConfigureAwait(false);

            if (removed)
            {
                LogRemoved(logger);
            }
            else
            {
                LogRemoveFailed(logger, exitCode, output.Trim(), error.Trim());
            }

            return removed;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or OperationCanceledException)
        {
            LogCheckFailed(logger, ex);
            return false;
        }
    }

    internal static async Task<(int ExitCode, string Output, string Error)> RunSchtasksAsync(
        IEnumerable<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = ConsoleEncoding,
            StandardErrorEncoding = ConsoleEncoding,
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

        return (process.ExitCode, output, error);
    }

    private static Encoding CreateConsoleEncoding()
    {
        // OEM code pages such as 866 come from the code pages provider (part of .NET, registered on demand).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding((int)GetOEMCP());
    }

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetOEMCP();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking the scheduled task of an older version failed")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed the auto-start scheduled task of an older version")]
    private static partial void LogRemoved(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Removing the scheduled task of an older version failed (exit code {ExitCode}): {Output} {Error}")]
    private static partial void LogRemoveFailed(ILogger logger, int exitCode, string output, string error);
}
