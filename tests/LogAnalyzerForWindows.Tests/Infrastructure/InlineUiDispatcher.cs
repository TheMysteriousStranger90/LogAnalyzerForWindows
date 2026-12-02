using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Runs dispatched work immediately on the calling thread.
/// </summary>
internal sealed class InlineUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => action();

    public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
    {
        action();
        return Task.CompletedTask;
    }
}
