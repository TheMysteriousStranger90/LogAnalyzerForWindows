namespace LogAnalyzerForWindows.ViewModels.Messages;

/// <summary>
/// Sent on the UI thread after stored entries were deleted (a session or the whole history).
/// </summary>
internal sealed record HistoryChangedMessage;
