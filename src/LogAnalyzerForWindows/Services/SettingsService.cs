using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using Microsoft.Extensions.Logging;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Application settings in <c>%LOCALAPPDATA%\AzioEventLogAnalyzer\settings.json</c>; the SMTP password is protected with DPAPI.
/// </summary>
internal sealed partial class SettingsService : ISettingsService
{
    private const string AppFolderName = "AzioEventLogAnalyzer";
    private const string SettingsFileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFilePath;
    private readonly byte[] _encryptionKey;
    private readonly IAutoStartTask _autoStartTask;
    private readonly ILogger _logger;
    private AppSettings _cachedSettings = new();

    public SettingsService(IAutoStartTask autoStartTask, ILogger<SettingsService> logger)
        : this(
            autoStartTask,
            logger,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), AppFolderName, SettingsFileName))
    {
    }

    /// <summary>
    /// For tests: other folders. DI only uses public constructors.
    /// </summary>
    /// <param name="settingsFolder">Folder of settings.json.</param>
    /// <param name="legacySettingsPath">Where older versions stored settings.json (moved once).</param>
    internal SettingsService(
        IAutoStartTask autoStartTask,
        ILogger<SettingsService> logger,
        string settingsFolder,
        string legacySettingsPath)
    {
        _autoStartTask = autoStartTask;
        _logger = logger;

        Directory.CreateDirectory(settingsFolder);
        _settingsFilePath = Path.Combine(settingsFolder, SettingsFileName);

        var machineId = Environment.MachineName + Environment.UserName;
        _encryptionKey = SHA256.HashData(Encoding.UTF8.GetBytes(machineId));

        MoveLegacySettingsFile(legacySettingsPath);
        LoadSettings();
    }

    internal string SettingsFilePath => _settingsFilePath;

    public AppSettings GetSettings() => _cachedSettings;

    public SmtpSettings GetSmtpSettings() => _cachedSettings.Smtp;

    public GeneralSettings GetGeneralSettings() => _cachedSettings.General;

    public bool IsSmtpConfigured() =>
        !string.IsNullOrWhiteSpace(_cachedSettings.Smtp.Server) &&
        _cachedSettings.Smtp.Port > 0 &&
        !string.IsNullOrWhiteSpace(_cachedSettings.Smtp.FromEmail) &&
        !string.IsNullOrWhiteSpace(_cachedSettings.Smtp.Password);

    public bool IsAutoStartManagedByWindows => _autoStartTask.IsManagedByWindows;

    public void OpenWindowsStartupSettings() => _autoStartTask.OpenWindowsStartupSettings();

    public async Task SaveSettingsAsync(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Auto-start first: the stored flag must say what is actually registered, also when the change failed.
        var autoStart = settings.General.AutoStartWithWindows;
        InvalidOperationException? autoStartError = null;
        try
        {
            await _autoStartTask.SetEnabledAsync(autoStart).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            autoStartError = ex;
            autoStart = await _autoStartTask.IsEnabledAsync().ConfigureAwait(false);
        }

        // The settings window does not edit the saved filters: keep the stored ones.
        await WriteAsync(new AppSettings
        {
            Smtp = settings.Smtp,
            General = new GeneralSettings
            {
                AutoStartWithWindows = autoStart,
                MinimizeToTray = settings.General.MinimizeToTray,
                StartMinimized = settings.General.StartMinimized
            },
            Retention = settings.Retention ?? _cachedSettings.Retention,
            SavedFilters = _cachedSettings.SavedFilters
        }).ConfigureAwait(false);

        if (autoStartError is not null)
        {
            throw new AutoStartException(autoStartError.Message, autoStartError);
        }
    }

    public Task SaveRetentionAsync(RetentionSettings retention)
    {
        ArgumentNullException.ThrowIfNull(retention);

        return WriteAsync(new AppSettings
        {
            Smtp = _cachedSettings.Smtp,
            General = _cachedSettings.General,
            Retention = retention,
            SavedFilters = _cachedSettings.SavedFilters
        });
    }

    public Task SaveSavedFiltersAsync(IReadOnlyList<SavedFilter> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);

        return WriteAsync(new AppSettings
        {
            Smtp = _cachedSettings.Smtp,
            General = _cachedSettings.General,
            Retention = _cachedSettings.Retention,
            SavedFilters = [.. filters]
        });
    }

    /// <summary>
    /// Writes the settings file (with the password protected) and makes <paramref name="settings"/> the current ones.
    /// </summary>
    private async Task WriteAsync(AppSettings settings)
    {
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
                General = settings.General,
                Retention = settings.Retention,
                SavedFilters = settings.SavedFilters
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
    }

    /// <summary>
    /// The registered state (the stored setting may be out of date).
    /// </summary>
    public Task<bool> IsAutoStartEnabledAsync(CancellationToken cancellationToken = default) =>
        _autoStartTask.IsEnabledAsync(cancellationToken);

    /// <summary>
    /// Settings were stored in Documents before; move them next to the database, once.
    /// </summary>
    private void MoveLegacySettingsFile(string legacyPath)
    {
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

    // Never log the password itself.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Protecting or unprotecting the SMTP password failed")]
    private static partial void LogPasswordProtectionFailed(ILogger logger, Exception exception);
}
