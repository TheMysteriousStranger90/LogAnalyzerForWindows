using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;
using LogAnalyzerForWindows.Models.Reader.Interfaces;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// A log monitor driven by the test: <see cref="Raise"/> delivers a batch as the real monitor would.
/// </summary>
internal sealed class FakeLogMonitor : ILogMonitor
{
    public bool IsMonitoring { get; private set; }

    public ILogReader? Reader { get; private set; }

    public event EventHandler<LogsChangedEventArgs>? LogsChanged;
    public event EventHandler? MonitoringStarted;
    public event EventHandler? MonitoringStopped;
    public event EventHandler<MonitoringFailedEventArgs>? MonitoringFailed;

    public void Monitor(ILogReader reader)
    {
        Reader = reader;
        IsMonitoring = true;
        MonitoringStarted?.Invoke(this, EventArgs.Empty);
    }

    public void StopMonitoring()
    {
        if (!IsMonitoring) return;

        IsMonitoring = false;
        MonitoringStopped?.Invoke(this, EventArgs.Empty);
    }

    public void Raise(IReadOnlyList<LogEntry> logs) => LogsChanged?.Invoke(this, new LogsChangedEventArgs(logs));

    public void Fail(string message) => MonitoringFailed?.Invoke(this, new MonitoringFailedEventArgs(message));
}
