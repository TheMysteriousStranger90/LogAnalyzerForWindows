using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using Microsoft.Extensions.Logging;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Application settings in <c>%LOCALAPPDATA%\AzioEventLogAnalyzer\settings.json</c>; the SMTP password is protected with DPAPI.
/// Auto-start is a scheduled task created on logon.
/// </summary>
internal sealed partial class SettingsService : ISettingsService
{
    private const string AppFolderName = "AzioEventLogAnalyzer";
    private const string SettingsFileName = "settings.json";
    private const string TaskName = "AzioEventLogAnalyzer";
    private const int SchtasksNotFoundExitCode = 1;
    private static readonly TimeSpan SchtasksTimeout = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFilePath;
    private readonly byte[] _encryptionKey;
    private readonly IElevationService _elevationService;
    private readonly ILogger _logger;
    private AppSettings _cachedSettings = new();

    public SettingsService(IElevationService elevationService, ILogger<SettingsService> logger)
    {
        _elevationService = elevationService;
        _logger = logger;

        var appFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppFolderName);
        Directory.CreateDirectory(appFolder);
        _settingsFilePath = Path.Combine(appFolder, SettingsFileName);

        var machineId = Environment.MachineName + Environment.UserName;
        _encryptionKey = SHA256.HashData(Encoding.UTF8.GetBytes(machineId));

        MoveLegacySettingsFile();
        LoadSettings();
    }

    public AppSettings GetSettings() => _cachedSettings;

    public SmtpSettings GetSmtpSettings() => _cachedSettings.Smtp;

    public GeneralSettings GetGeneralSettings() => _cachedSettings.General;

    public bool IsSmtpConfigured() =>
        !string.IsNullOrWhiteSpace(_cachedSettings.Smtp.Server) &&
        _cachedSettings.Smtp.Port > 0 &&
        !string.IsNullOrWhiteSpace(_cachedSettings.Smtp.FromEmail) &&
        !string.IsNullOrWhiteSpace(_cachedSettings.Smtp.Password);

    public async Task SaveSettingsAsync(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            var settingsToSave = new AppSettings
            {
                Smtp = new SmtpSettings
                {
                    Server = settings.Smtp.Server,
                    Port = settings.Smtp.Port,
                    FromEmail = settings.Smtp.FromEmail,
                    FromName = settings.Smtp.FromName,
                    Password = EncryptPassword(settings.Smtp.Password),
                    UseTls = settings.Smtp.UseTls
                },
                General = settings.General
            };

            var json = JsonSerializer.Serialize(settingsToSave, JsonOptions);
            await File.WriteAllTextAsync(_settingsFilePath, json).ConfigureAwait(false);

            _cachedSettings = settings;
        }
        catch (IOException ex)
        {
            LogSaveFailed(_logger, ex);
            throw;
        }

        await UpdateAutoStartTaskAsync(settings.General.AutoStartWithWindows).ConfigureAwait(false);
    }

    /// <summary>
    /// Asks the Task Scheduler whether the auto-start task exists (the stored setting may be out of date).
    /// </summary>
    public async Task<bool> IsAutoStartEnabledAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var exitCode = await RunSchtasksAsync(["/Query", "/TN", TaskName], cancellationToken).ConfigureAwait(false);
            return exitCode == 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or OperationCanceledException)
        {
            LogAutoStartCheckFailed(_logger, ex);
            return _cachedSettings.General.AutoStartWithWindows;
        }
    }

    /// <summary>
    /// Settings were stored in Documents before; move them next to the database, once.
    /// </summary>
    private void MoveLegacySettingsFile()
    {
        var legacyPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            AppFolderName,
            SettingsFileName);

        if (File.Exists(_settingsFilePath) || !File.Exists(legacyPath))
        {
            return;
        }

        try
        {
            File.Move(legacyPath, _settingsFilePath);
            LogLegacySettingsMoved(_logger);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The old file stays where it is; defaults are used and the next save writes the new location.
            LogLegacySettingsMoveFailed(_logger, ex);
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                _cachedSettings = new AppSettings();
                return;
            }

            var json = File.ReadAllText(_settingsFilePath);
            var loadedSettings = JsonSerializer.Deserialize<AppSettings>(json);

            if (loadedSettings is not null)
            {
                loadedSettings.Smtp.Password = DecryptPassword(loadedSettings.Smtp.Password);
                _cachedSettings = loadedSettings;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LogLoadFailed(_logger, ex);
            _cachedSettings = new AppSettings();
        }
    }

    private async Task UpdateAutoStartTaskAsync(bool enable)
    {
        try
        {
            if (enable)
            {
                await CreateScheduledTaskAsync().ConfigureAwait(false);
            }
            else
            {
                await DeleteScheduledTaskAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or OperationCanceledException)
        {
            LogAutoStartUpdateFailed(_logger, ex);
            throw new InvalidOperationException($"Failed to update auto-start: {ex.Message}", ex);
        }
    }

    private async Task CreateScheduledTaskAsync()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            throw new InvalidOperationException("Cannot determine executable path");
        }

        // HIGHEST needs administrator rights. Without them the task starts the app with the user's rights.
        var runLevel = _elevationService.IsElevated ? "HIGHEST" : "LIMITED";

        string[] arguments =
        [
            "/Create", "/TN", TaskName,
            "/TR", $"\"{exePath}\"",
            "/SC", "ONLOGON",
            "/RL", runLevel,
            "/DELAY", "0000:30",
            "/F"
        ];

        var exitCode = await RunSchtasksAsync(arguments).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"schtasks.exe failed with exit code {exitCode}.");
        }

        LogAutoStartTaskCreated(_logger, TaskName, runLevel);
    }

    private async Task DeleteScheduledTaskAsync()
    {
        var exitCode = await RunSchtasksAsync(["/Delete", "/TN", TaskName, "/F"]).ConfigureAwait(false);

        switch (exitCode)
        {
            case 0:
                LogAutoStartTaskDeleted(_logger, TaskName);
                break;
            case SchtasksNotFoundExitCode:
                // The task did not exist: nothing to delete.
                break;
            default:
                throw new InvalidOperationException($"schtasks.exe failed with exit code {exitCode}.");
        }
    }

    /// <returns>The exit code of schtasks.exe.</returns>
    private async Task<int> RunSchtasksAsync(IEnumerable<string> arguments, CancellationToken cancellationToken = default)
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
            LogSchtasksFailed(_logger, process.ExitCode, output, error);
        }

        return process.ExitCode;
    }

    private string EncryptPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
            return string.Empty;

        try
        {
            var passwordBytes = Encoding.UTF8.GetBytes(password);
            var encryptedBytes = ProtectedData.Protect(passwordBytes, _encryptionKey, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encryptedBytes);
        }
        catch (CryptographicException ex)
        {
            LogPasswordProtectionFailed(_logger, ex);
            return string.Empty;
        }
    }

    private string DecryptPassword(string encryptedPassword)
    {
        if (string.IsNullOrEmpty(encryptedPassword))
            return string.Empty;

        try
        {
            var encryptedBytes = Convert.FromBase64String(encryptedPassword);
            var decryptedBytes = ProtectedData.Unprotect(encryptedBytes, _encryptionKey, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decryptedBytes);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            LogPasswordProtectionFailed(_logger, ex);
            return string.Empty;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Saving settings failed")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading settings failed; using defaults")]
    private static partial void LogLoadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Settings moved from Documents to the local application data folder")]
    private static partial void LogLegacySettingsMoved(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Moving settings from Documents failed")]
    private static partial void LogLegacySettingsMoveFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking the auto-start task failed")]
    private static partial void LogAutoStartCheckFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Updating the auto-start task failed")]
    private static partial void LogAutoStartUpdateFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-start task {TaskName} created (run level {RunLevel})")]
    private static partial void LogAutoStartTaskCreated(ILogger logger, string taskName, string runLevel);

    [LoggerMessage(Level = LogLevel.Information, Message = "Auto-start task {TaskName} deleted")]
    private static partial void LogAutoStartTaskDeleted(ILogger logger, string taskName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "schtasks exited with {ExitCode}. Output: {Output} Error: {Error}")]
    private static partial void LogSchtasksFailed(ILogger logger, int exitCode, string output, string error);

    // Never log the password itself.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Protecting or unprotecting the SMTP password failed")]
    private static partial void LogPasswordProtectionFailed(ILogger logger, Exception exception);
}
