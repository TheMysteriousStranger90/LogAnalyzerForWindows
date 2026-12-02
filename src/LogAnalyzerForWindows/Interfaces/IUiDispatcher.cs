namespace LogAnalyzerForWindows.Interfaces;

/// <summary>
/// Runs code on the UI thread. Only for callbacks that arrive on background threads (log monitor, file watcher):
/// code that starts on the UI thread resumes there after <c>await</c> and needs no dispatching.
/// </summary>
internal interface IUiDispatcher
{
    /// <summary>
    /// Queues <paramref name="action"/> on the UI thread and returns immediately.
    /// </summary>
    void Post(Action action);

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread with background priority, so input and rendering stay responsive.
    /// </summary>
    Task InvokeAsync(Action action, CancellationToken cancellationToken = default);
}
