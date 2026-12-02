using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace LogAnalyzerForWindows.Tests.Services;

public sealed class SettingsServiceTests : IDisposable
{
    private const string Password = "s3cret-P@ss";

    private readonly TempDirectory _directory = new();
    private readonly FakeAutoStartTask _autoStart = new();

    private string SettingsFolder => _directory.Combine("LocalAppData");

    private string LegacyPath => _directory.Combine("Documents", "settings.json");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SettingsService CreateService() =>
        new(_autoStart, NullLogger<SettingsService>.Instance, SettingsFolder, LegacyPath);

    private static AppSettings CreateSettings(bool autoStart = false) => new()
    {
        Smtp = new SmtpSettings
        {
            Server = "smtp.example.com",
            Port = 465,
            FromEmail = "sender@example.com",
            FromName = "Sender",
            Password = Password,
            UseTls = true
        },
        General = new GeneralSettings { AutoStartWithWindows = autoStart, MinimizeToTray = true }
    };

    [Fact]
    public async Task SaveSettingsAsync_ThenNewInstance_RestoresAllValues()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.SaveSettingsAsync(CreateSettings());
        var reloaded = CreateService().GetSettings();

        // Assert
        Assert.Equal("smtp.example.com", reloaded.Smtp.Server);
        Assert.Equal(465, reloaded.Smtp.Port);
        Assert.Equal(Password, reloaded.Smtp.Password);
        Assert.True(reloaded.General.MinimizeToTray);
    }

    [Fact]
    public async Task SaveSettingsAsync_Password_IsNotStoredInPlainText()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.SaveSettingsAsync(CreateSettings());

        // Assert
        var json = await File.ReadAllTextAsync(service.SettingsFilePath, Ct);
        Assert.DoesNotContain(Password, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveSettingsAsync_AutoStartEnabled_RegistersAutoStart()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.SaveSettingsAsync(CreateSettings(autoStart: true));

        // Assert
        Assert.True(_autoStart.IsEnabled);
    }

    [Fact]
    public async Task Constructor_SettingsOnlyInDocuments_MovesThemToSettingsFolder()
    {
        // Arrange
        Directory.CreateDirectory(Path.GetDirectoryName(LegacyPath)!);
        await File.WriteAllTextAsync(LegacyPath, """{ "Smtp": { "Server": "legacy.example.com", "Port": 25 } }""", Ct);

        // Act
        var service = CreateService();

        // Assert
        Assert.Equal("legacy.example.com", service.GetSmtpSettings().Server);
        Assert.False(File.Exists(LegacyPath));
        Assert.True(File.Exists(service.SettingsFilePath));
    }

    [Fact]
    public async Task Constructor_CorruptFile_UsesDefaults()
    {
        // Arrange
        Directory.CreateDirectory(SettingsFolder);
        await File.WriteAllTextAsync(Path.Combine(SettingsFolder, "settings.json"), "{ not json", Ct);

        // Act
        var service = CreateService();

        // Assert
        Assert.Equal(string.Empty, service.GetSmtpSettings().Server);
        Assert.False(service.IsSmtpConfigured());
    }

    [Fact]
    public async Task SaveSavedFiltersAsync_ThenNewInstance_RestoresThem()
    {
        // Arrange
        var service = CreateService();
        SavedFilter filter = new() { Name = "Failed logons", EventId = 4625, FieldName = "TargetUserName", FieldValue = "admin" };

        // Act
        await service.SaveSavedFiltersAsync([filter]);

        // Assert
        Assert.Equal(filter, Assert.Single(CreateService().GetSettings().SavedFilters));
    }

    [Fact]
    public async Task SaveSettingsAsync_AfterFiltersWereSaved_KeepsTheFilters()
    {
        // Arrange
        var service = CreateService();
        await service.SaveSavedFiltersAsync([new SavedFilter { Name = "Disk", SearchText = "disk" }]);

        // Act: the settings window passes settings without filters.
        await service.SaveSettingsAsync(CreateSettings());

        // Assert
        Assert.Equal("Disk", Assert.Single(CreateService().GetSettings().SavedFilters).Name);
        Assert.Equal(Password, CreateService().GetSmtpSettings().Password);
    }

    public void Dispose() => _directory.Dispose();
}
