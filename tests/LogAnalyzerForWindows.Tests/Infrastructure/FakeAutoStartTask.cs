using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

internal sealed class FakeAutoStartTask : IAutoStartTask
{
    public bool IsEnabled { get; private set; }

    public Task<bool> IsEnabledAsync(CancellationToken cancellationToken = default) => Task.FromResult(IsEnabled);

    public Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        IsEnabled = enabled;
        return Task.CompletedTask;
    }
}
