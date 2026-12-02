using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

internal sealed class FakeElevationService(bool isElevated) : IElevationService
{
    public bool IsElevated { get; } = isElevated;

    public event EventHandler? ElevatedInstanceStarted;

    public bool TryRestartElevated()
    {
        ElevatedInstanceStarted?.Invoke(this, EventArgs.Empty);
        return false;
    }
}
