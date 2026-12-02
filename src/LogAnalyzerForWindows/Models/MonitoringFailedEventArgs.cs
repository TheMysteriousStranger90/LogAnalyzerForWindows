namespace LogAnalyzerForWindows.Models;

/// <summary>
/// Describes why a monitoring session ended with an error (e.g. no access to the log).
/// </summary>
internal sealed class MonitoringFailedEventArgs(string message) : EventArgs
{
    public string Message { get; } = message;
}
