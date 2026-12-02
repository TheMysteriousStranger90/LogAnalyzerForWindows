namespace LogAnalyzerForWindows.ViewModels.Messages;

/// <summary>
/// Sent on the UI thread when a monitoring session starts or stops.
/// </summary>
internal sealed record MonitoringStateChangedMessage(bool IsMonitoring);
