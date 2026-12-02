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

    [Fact]
    public void Constructor_SettingsWithoutRetention_LeavesItUnset()
    {
        // Act (no file: as for every version before retention)
        var service = CreateService();

        // Assert
        Assert.Null(service.GetSettings().Retention);
    }

    [Fact]
    public async Task SaveRetentionAsync_Values_AreRestoredAndOtherSettingsKept()
    {
        // Arrange
        var service = CreateService();
        await service.SaveSettingsAsync(CreateSettings());

        // Act
        await service.SaveRetentionAsync(RetentionSettings.KeepEverything());

        // Assert
        var reloaded = CreateService().GetSettings();
        Assert.Equal(0, reloaded.Retention?.KeepDays);
        Assert.Equal(0, reloaded.Retention?.MaxDatabaseSizeMb);
        Assert.Equal(Password, reloaded.Smtp.Password);
    }

    [Theory]
    [InlineData(true, RetentionSettings.DefaultKeepDays, RetentionSettings.DefaultMaxDatabaseSizeMb)]
    [InlineData(false, 0, 0)]
    public void ForFirstRun_NewOrExistingDatabase_ChoosesTheLimits(bool isNewDatabase, int keepDays, int maxMb)
    {
        // Act
        var retention = RetentionSettings.ForFirstRun(isNewDatabase);

        // Assert
        Assert.Equal(keepDays, retention.KeepDays);
        Assert.Equal(maxMb, retention.MaxDatabaseSizeMb);
    }

    [Fact]
    public async Task SaveSavedFiltersAsync_AfterRetentionWasSaved_KeepsTheRetention()
    {
        // Arrange
        var service = CreateService();
        var settings = CreateSettings();
        settings.Retention = new RetentionSettings { KeepDays = 7, MaxDatabaseSizeMb = 100 };
        await service.SaveSettingsAsync(settings);

        // Act
        await service.SaveSavedFiltersAsync([new SavedFilter { Name = "Any" }]);

        // Assert
        var retention = CreateService().GetSettings().Retention;
        Assert.Equal(7, retention?.KeepDays);
        Assert.Equal(100, retention?.MaxDatabaseSizeMb);
    }

    [Fact]
    public async Task SaveSettingsAsync_AutoStartCannotBeChanged_SavesTheRestWithTheActualState()
    {
        // Arrange
        _autoStart.Error = new InvalidOperationException("Access is denied.");
        var service = CreateService();

        // Act
        var error = await Record.ExceptionAsync(() => service.SaveSettingsAsync(CreateSettings(autoStart: true)));

        // Assert
        Assert.IsType<AutoStartException>(error);
        var reloaded = CreateService().GetSettings();
        Assert.False(reloaded.General.AutoStartWithWindows); // what is registered, not what was asked for
        Assert.Equal("smtp.example.com", reloaded.Smtp.Server);
        Assert.True(reloaded.General.MinimizeToTray);
    }

    [Fact]
    public async Task SaveSettingsAsync_AutoStartManagedByWindows_DoesNotFail()
    {
        // Arrange
        _autoStart.IsManagedByWindows = true;
        var service = CreateService();

        // Act
        await service.SaveSettingsAsync(CreateSettings(autoStart: true));

        // Assert
        Assert.True(service.IsAutoStartManagedByWindows);
    }

    public void Dispose() => _directory.Dispose();
}
