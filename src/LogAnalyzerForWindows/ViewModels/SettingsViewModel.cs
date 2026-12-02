using System.Data.Common;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.ViewModels.Messages;

namespace LogAnalyzerForWindows.ViewModels;

/// <remarks>Used from the UI thread (the settings dialog).</remarks>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private const int DefaultSmtpPort = 587;

    private readonly ISettingsService _settingsService;
    private readonly IEmailService _emailService;
    private readonly IDatabaseMaintenanceService _maintenanceService;
    private readonly IMessenger _messenger;

    public SettingsViewModel(
        ISettingsService settingsService,
        IEmailService emailService,
        IDatabaseMaintenanceService maintenanceService,
        IMessenger messenger)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _emailService = emailService ?? throw new ArgumentNullException(nameof(emailService));
        _maintenanceService = maintenanceService ?? throw new ArgumentNullException(nameof(maintenanceService));
        _messenger = messenger ?? throw new ArgumentNullException(nameof(messenger));

        LoadSettings();
    }

    /// <summary>Entries with an older event time are deleted; 0 keeps everything.</summary>
    [ObservableProperty]
    public partial int KeepDays { get; set; } = RetentionSettings.DefaultKeepDays;

    /// <summary>Above this size the oldest entries are deleted; 0 means no limit.</summary>
    [ObservableProperty]
    public partial int MaxDatabaseSizeMb { get; set; } = RetentionSettings.DefaultMaxDatabaseSizeMb;

    [ObservableProperty]
    public partial string DatabaseSizeText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyRetentionNowCommand), nameof(CompactDatabaseCommand))]
    public partial bool IsMaintaining { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestSmtpCommand))]
    public partial string SmtpServer { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestSmtpCommand))]
    public partial int SmtpPort { get; set; } = DefaultSmtpPort;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestSmtpCommand))]
    public partial string FromEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FromName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestSmtpCommand))]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool UseTls { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoStartWithWindows { get; set; }

    /// <summary>The Store (MSIX) version: auto-start is turned on in Windows Settings > Apps > Startup.</summary>
    public bool IsAutoStartManagedByWindows => _settingsService.IsAutoStartManagedByWindows;

    [RelayCommand]
    private void OpenWindowsStartupSettings() => _settingsService.OpenWindowsStartupSettings();

    [ObservableProperty]
    public partial bool MinimizeToTray { get; set; }

    [ObservableProperty]
    public partial bool StartMinimized { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(TestSmtpCommand))]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(TestSmtpCommand))]
    public partial bool IsTesting { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestSmtpCommand))]
    public partial string TestEmail { get; set; } = string.Empty;

    private void LoadSettings()
    {
        var settings = _settingsService.GetSettings();

        SmtpServer = settings.Smtp.Server;
        SmtpPort = settings.Smtp.Port;
        FromEmail = settings.Smtp.FromEmail;
        FromName = settings.Smtp.FromName;
        Password = settings.Smtp.Password;
        UseTls = settings.Smtp.UseTls;

        // The stored value is shown at once; the Task Scheduler check below corrects it if needed.
        AutoStartWithWindows = settings.General.AutoStartWithWindows;
        _ = RefreshAutoStartStateAsync();
        MinimizeToTray = settings.General.MinimizeToTray;
        StartMinimized = settings.General.StartMinimized;

        var retention = settings.Retention ?? RetentionSettings.KeepEverything();
        KeepDays = retention.KeepDays;
        MaxDatabaseSizeMb = retention.MaxDatabaseSizeMb;
        _ = RefreshDatabaseSizeAsync();

        TestEmail = FromEmail;
    }

    private async Task RefreshDatabaseSizeAsync()
    {
        try
        {
            DatabaseSizeText = $"Current size: {FormatMegabytes(await _maintenanceService.GetDatabaseSizeAsync())}";
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException)
        {
            DatabaseSizeText = "Current size: unknown";
        }
    }

    private static string FormatMegabytes(long bytes) =>
        (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";

    private RetentionSettings CurrentRetention() => new()
    {
        KeepDays = Math.Max(0, KeepDays),
        MaxDatabaseSizeMb = Math.Max(0, MaxDatabaseSizeMb)
    };

    private bool CanMaintain() => !IsMaintaining;

    /// <summary>
    /// Applies the retention values shown (saved or not) now, instead of waiting for the next automatic run.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanMaintain))]
    private async Task ApplyRetentionNowAsync()
    {
        IsMaintaining = true;
        StatusMessage = "Applying retention...";

        try
        {
            var result = await _maintenanceService.ApplyRetentionAsync(CurrentRetention());
            if (result.Deleted > 0)
            {
                _messenger.Send(new HistoryChangedMessage());
            }

            StatusMessage = result.Deleted > 0
                ? $"Deleted {result.Deleted} old entries. Database size: {FormatMegabytes(result.SizeBytes)}."
                : "Nothing to delete: the history is within the limits.";
            DatabaseSizeText = $"Current size: {FormatMegabytes(result.SizeBytes)}";
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException)
        {
            StatusMessage = $"Applying retention failed: {ex.Message}";
        }
        finally
        {
            IsMaintaining = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanMaintain))]
    private async Task CompactDatabaseAsync()
    {
        IsMaintaining = true;
        StatusMessage = "Compacting the database...";

        try
        {
            var compacted = await _maintenanceService.CompactAsync();
            await RefreshDatabaseSizeAsync();
            StatusMessage = compacted
                ? $"Database compacted. {DatabaseSizeText}."
                : "The database is busy (for example, monitoring is running). Try again later.";
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or IOException)
        {
            StatusMessage = $"Compacting failed: {ex.Message}";
        }
        finally
        {
            IsMaintaining = false;
        }
    }

    private async Task RefreshAutoStartStateAsync()
    {
        AutoStartWithWindows = await _settingsService.IsAutoStartEnabledAsync();
    }

    private bool CanSave() => !IsSaving && !IsTesting;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        IsSaving = true;
        StatusMessage = "Saving settings...";

        try
        {
            await SaveSettingsCoreAsync();
            StatusMessage = "Settings saved successfully!";
        }
        catch (AutoStartException ex)
        {
            await RefreshAutoStartStateAsync();
            StatusMessage = $"Settings saved, but 'Start with Windows' was not changed: {ex.Message}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            StatusMessage = $"Error saving settings: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    private Task SaveSettingsCoreAsync()
    {
        var settings = new AppSettings
        {
            Smtp = new SmtpSettings
            {
                Server = SmtpServer,
                Port = SmtpPort,
                FromEmail = FromEmail,
                FromName = FromName,
                Password = Password,
                UseTls = UseTls
            },
            General = new GeneralSettings
            {
                AutoStartWithWindows = AutoStartWithWindows,
                MinimizeToTray = MinimizeToTray,
                StartMinimized = StartMinimized
            },
            Retention = CurrentRetention()
        };

        return _settingsService.SaveSettingsAsync(settings);
    }

    private bool CanTestSmtp() =>
        !IsTesting && !IsSaving &&
        !string.IsNullOrWhiteSpace(SmtpServer) &&
        SmtpPort > 0 &&
        !string.IsNullOrWhiteSpace(FromEmail) &&
        !string.IsNullOrWhiteSpace(Password) &&
        !string.IsNullOrWhiteSpace(TestEmail);

    [RelayCommand(CanExecute = nameof(CanTestSmtp))]
    private async Task TestSmtpAsync()
    {
        IsTesting = true;
        StatusMessage = "Testing SMTP connection...";

        try
        {
            // The email service reads the saved settings, so the test uses what is on screen.
            await SaveSettingsCoreAsync();

            await _emailService.SendEmailAsync(
                "Test Recipient",
                TestEmail,
                "AzioEventLog Analyzer - SMTP Test",
                "This is a test email from AzioEventLog Analyzer for Windows. If you received this, your SMTP settings are configured correctly.",
                string.Empty);

            StatusMessage = $"Test email sent successfully to {TestEmail}!";
        }
        catch (InvalidOperationException ex)
        {
            StatusMessage = $"SMTP test failed: {ex.Message}";
        }
        catch (IOException ex)
        {
            StatusMessage = $"Connection error: {ex.Message}";
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand]
    private void ResetToDefault()
    {
        SmtpServer = string.Empty;
        SmtpPort = DefaultSmtpPort;
        FromEmail = string.Empty;
        FromName = string.Empty;
        Password = string.Empty;
        UseTls = true;

        AutoStartWithWindows = false;
        MinimizeToTray = false;
        StartMinimized = false;

        KeepDays = RetentionSettings.DefaultKeepDays;
        MaxDatabaseSizeMb = RetentionSettings.DefaultMaxDatabaseSizeMb;

        StatusMessage = "Settings reset to defaults. Click Save to apply.";
    }
}
