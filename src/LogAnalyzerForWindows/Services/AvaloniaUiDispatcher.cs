using Avalonia.Threading;
using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Services;

internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    public async Task InvokeAsync(Action action, CancellationToken cancellationToken = default) =>
        await Dispatcher.UIThread.InvokeAsync(action, DispatcherPriority.Background, cancellationToken);
}
