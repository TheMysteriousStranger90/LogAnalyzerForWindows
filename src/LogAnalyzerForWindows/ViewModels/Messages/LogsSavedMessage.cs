namespace LogAnalyzerForWindows.ViewModels.Messages;

/// <summary>
/// Sent on the UI thread after monitored entries were written to the database.
/// </summary>
internal sealed record LogsSavedMessage(string SessionId);
