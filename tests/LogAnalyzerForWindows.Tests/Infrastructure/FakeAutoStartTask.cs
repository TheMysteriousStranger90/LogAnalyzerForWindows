using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

internal sealed class FakeAutoStartTask : IAutoStartTask
{
    public bool IsEnabled { get; private set; }

    public bool IsManagedByWindows { get; set; }

    /// <summary>When set, <see cref="SetEnabledAsync"/> fails with it and leaves <see cref="IsEnabled"/> unchanged.</summary>
    public InvalidOperationException? Error { get; set; }

    public int OpenSettingsCount { get; private set; }

    public Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default) => Task.FromResult(IsEnabled);

    public Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        if (Error is not null)
        {
            return Task.FromException(Error);
        }

        IsEnabled = enabled;
        return Task.CompletedTask;
    }

    public void OpenWindowsStartupSettings() => OpenSettingsCount++;
}
