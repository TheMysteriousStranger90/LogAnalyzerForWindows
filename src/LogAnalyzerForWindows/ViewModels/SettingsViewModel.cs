using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.ViewModels;

/// <remarks>Used from the UI thread (the settings dialog).</remarks>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private const int DefaultSmtpPort = 587;

    private readonly ISettingsService _settingsService;
    private readonly IEmailService _emailService;

    public SettingsViewModel(ISettingsService settingsService, IEmailService emailService)
    {
        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _emailService = emailService ?? throw new ArgumentNullException(nameof(emailService));

        LoadSettings();
    }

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

    public event Action? SettingsSaved;

    private void LoadSettings()
    {
        var settings = _settingsService.GetSettings();

        SmtpServer = settings.Smtp.Server;
        SmtpPort = settings.Smtp.Port;
        FromEmail = settings.Smtp.FromEmail;
        FromName = settings.Smtp.FromName;
        Password = settings.Smtp.Password;
        UseTls = settings.Smtp.UseTls;

        AutoStartWithWindows = _settingsService.IsAutoStartEnabled();
        MinimizeToTray = settings.General.MinimizeToTray;
        StartMinimized = settings.General.StartMinimized;

        TestEmail = FromEmail;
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
            SettingsSaved?.Invoke();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Error saving settings: {ex.Message}");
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
            }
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
            Debug.WriteLine($"SMTP test failed: {ex.Message}");
            StatusMessage = $"SMTP test failed: {ex.Message}";
        }
        catch (IOException ex)
        {
            Debug.WriteLine($"SMTP test IO error: {ex.Message}");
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

        StatusMessage = "Settings reset to defaults. Click Save to apply.";
    }
}
