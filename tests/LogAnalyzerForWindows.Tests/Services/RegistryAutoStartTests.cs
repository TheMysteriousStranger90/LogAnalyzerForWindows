using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace LogAnalyzerForWindows.Tests.Services;

/// <summary>
/// Runs against a throw-away key under HKCU\Software, never the real Run key.
/// </summary>
public sealed class RegistryAutoStartTests : IDisposable
{
    private const string ExePath = @"C:\Program Files\Azio\AzioEventLogAnalyzer.exe";

    private readonly string _keyPath = $@"Software\AzioEventLogAnalyzer.Tests\{Guid.NewGuid():N}";
    private readonly FakeLegacyTask _legacy = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RegistryAutoStart CreateAutoStart(bool isPackaged = false) =>
        new(_legacy, NullLogger.Instance, _keyPath, ExePath, isPackaged);

    private string? RunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_keyPath);
        return key?.GetValue(RegistryAutoStart.ValueName) as string;
    }

    [Fact]
    public async Task SetEnabledAsync_True_WritesTheQuotedExecutablePath()
    {
        // Arrange
        var autoStart = CreateAutoStart();

        // Act
        await autoStart.SetEnabledAsync(true, Ct);

        // Assert
        Assert.Equal($"\"{ExePath}\"", RunValue());
        Assert.True(await autoStart.IsEnabledAsync(Ct));
    }

    [Fact]
    public async Task SetEnabledAsync_FalseAfterTrue_RemovesTheEntry()
    {
        // Arrange
        var autoStart = CreateAutoStart();
        await autoStart.SetEnabledAsync(true, Ct);

        // Act
        await autoStart.SetEnabledAsync(false, Ct);

        // Assert
        Assert.Null(RunValue());
        Assert.False(await autoStart.IsEnabledAsync(Ct));
    }

    [Fact]
    public async Task SetEnabledAsync_PackagedApplication_LeavesItToWindows()
    {
        // Arrange
        var autoStart = CreateAutoStart(isPackaged: true);

        // Act
        await autoStart.SetEnabledAsync(true, Ct);

        // Assert
        Assert.True(autoStart.IsManagedByWindows);
        Assert.Null(RunValue());
        Assert.False(await autoStart.IsEnabledAsync(Ct));
    }

    [Fact]
    public async Task SetEnabledAsync_TaskOfAnOlderVersion_IsRemoved()
    {
        // Arrange
        _legacy.Exists = true;
        var autoStart = CreateAutoStart();

        // Act
        await autoStart.SetEnabledAsync(true, Ct);

        // Assert: otherwise the application would start twice.
        Assert.False(_legacy.Exists);
        Assert.Equal($"\"{ExePath}\"", RunValue());
    }

    [Fact]
    public async Task SetEnabledAsync_FalseWithATaskOnlyAnAdministratorCanRemove_ThrowsAndStaysEnabled()
    {
        // Arrange
        _legacy.Exists = true;
        _legacy.CanRemove = false;
        var autoStart = CreateAutoStart();

        // Act
        var error = await Record.ExceptionAsync(() => autoStart.SetEnabledAsync(false, Ct));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.True(await autoStart.IsEnabledAsync(Ct)); // the old task still starts the application
    }

    public void Dispose() =>
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\AzioEventLogAnalyzer.Tests", throwOnMissingSubKey: false);

    private sealed class FakeLegacyTask : ILegacyAutoStartTask
    {
        public bool Exists { get; set; }

        public bool CanRemove { get; set; } = true;

        public Task<bool> ExistsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Exists);

        public Task<bool> TryRemoveAsync(CancellationToken cancellationToken = default)
        {
            if (CanRemove)
            {
                Exists = false;
            }

            return Task.FromResult(!Exists);
        }
    }
}
