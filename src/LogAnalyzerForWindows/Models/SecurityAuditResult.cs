namespace LogAnalyzerForWindows.Models;

/// <param name="LimitReached">A query returned more events than the limit; only the newest were read.</param>
internal sealed record SecurityAuditResult(IReadOnlyList<SecurityEvent> Events, bool LimitReached);
