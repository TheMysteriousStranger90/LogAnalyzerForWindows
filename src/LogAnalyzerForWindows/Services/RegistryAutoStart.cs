using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Auto-start through the current user's Run registry key, which needs no administrator rights
/// (a logon-triggered scheduled task does). The packaged application uses the startup task declared in its
/// manifest instead, which the user turns on in Windows Settings.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class RegistryAutoStart : IAutoStartTask
{
    internal const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "AzioEventLogAnalyzer";

    private readonly ILegacyAutoStartTask _legacyTask;
    private readonly ILogger _logger;
    private readonly string _runKeyPath;
    private readonly string? _executablePath;

    public RegistryAutoStart(ILegacyAutoStartTask legacyTask, ILogger<RegistryAutoStart> logger)
        : this(legacyTask, logger, RunKeyPath, Environment.ProcessPath, PackageInfo.IsPackaged)
    {
    }

    /// <summary>
    /// For tests: another registry key, executable and packaging. DI only uses public constructors.
    /// </summary>
    internal RegistryAutoStart(
        ILegacyAutoStartTask legacyTask,
        ILogger logger,
        string runKeyPath,
        string? executablePath,
        bool isPackaged)
    {
        _legacyTask = legacyTask;
        _logger = logger;
        _runKeyPath = runKeyPath;
        _executablePath = executablePath;
        IsManagedByWindows = isPackaged;
    }

    public bool IsManagedByWindows { get; }

    public async Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default)
    {
        if (IsManagedByWindows)
        {
            return false;
        }

        using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath);
        return key?.GetValue(ValueName) is string ||
               await _legacyTask.ExistsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        if (IsManagedByWindows)
        {
            return;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(_runKeyPath, writable: true);
            if (enabled)
            {
                if (string.IsNullOrEmpty(_executablePath))
                {
                    throw new InvalidOperationException("Cannot determine the executable path.");
                }

                key.SetValue(ValueName, $"\"{_executablePath}\"", RegistryValueKind.String);
                LogEnabled(_logger);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                LogDisabled(_logger);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException)
        {
            throw new InvalidOperationException($"Cannot change the Run registry entry: {ex.Message}", ex);
        }

        // Versions before 1.6 registered a logon task instead: left in place it starts the application a second time
        // (enabled) or keeps starting it (disabled).
        if (await _legacyTask.ExistsAsync(cancellationToken).ConfigureAwait(false) &&
            !await _legacyTask.TryRemoveAsync(cancellationToken).ConfigureAwait(false))
        {
            LogLegacyTaskKept(_logger);
            if (!enabled)
            {
                throw new InvalidOperationException(
                    "An older version registered auto-start as a scheduled task that only an administrator can remove. " +
                    "Use 'Restart as Administrator' and turn it off again.");
            }
        }
    }

    public void OpenWindowsStartupSettings()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            LogOpenSettingsFailed(_logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-start enabled (Run registry entry)")]
    private static partial void LogEnabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-start disabled (Run registry entry)")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The scheduled task of an older version could not be removed")]
    private static partial void LogLegacyTaskKept(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Opening Windows startup settings failed")]
    private static partial void LogOpenSettingsFailed(ILogger logger, Exception exception);
}
