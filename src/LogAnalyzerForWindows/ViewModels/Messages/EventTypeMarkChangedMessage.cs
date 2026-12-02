using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.ViewModels.Messages;

/// <summary>
/// Sent on the UI thread after the user marked a kind of event as known or muted (<see langword="null"/>: mark removed).
/// </summary>
internal sealed record EventTypeMarkChangedMessage(string Fingerprint, EventTypeMark? Mark);
