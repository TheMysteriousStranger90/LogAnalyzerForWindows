using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Returns <see cref="Events"/> and records every call (file and period).
/// </summary>
internal sealed class FakeSecurityAuditService : ISecurityAuditService
{
    public List<SecurityEvent> Events { get; } = [];

    public List<(string? FilePath, TimeSpan? Period)> Calls { get; } = [];

    public Task<SecurityAuditResult> ReadAsync(string? filePath, TimeSpan? period, CancellationToken cancellationToken = default)
    {
        Calls.Add((filePath, period));
        return Task.FromResult(new SecurityAuditResult([.. Events], LimitReached: false));
    }
}
