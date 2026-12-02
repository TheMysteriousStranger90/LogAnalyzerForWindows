using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Tests.Models;

public sealed class SecurityAuditAggregatorTests
{
    private static readonly DateTime T0 = new(2026, 3, 4, 10, 0, 0);

    private static SecurityEvent Failed(string account, string? ip, int minutes) =>
        new(SecurityEventKind.FailedLogon, 4625, T0.AddMinutes(minutes), Account: account, Domain: "PC", IpAddress: ip);

    private static SecurityEvent Privileged(string account, string sid = "S-1-5-21-1-2-3-1001") =>
        new(SecurityEventKind.SpecialPrivileges, 4672, T0, Account: account, AccountSid: sid);

    [Fact]
    public void Summarize_MixedEvents_CountsEachKind()
    {
        // Arrange
        SecurityEvent[] events =
        [
            Failed("bob", "10.0.0.5", 0),
            Failed("bob", "10.0.0.5", 1),
            new(SecurityEventKind.RemoteLogon, 4624, T0, Account: "alice", IpAddress: "10.0.0.9"),
            Privileged("alice"),
            new(SecurityEventKind.AccountChange, 4732, T0, Account: "Administrators", Member: "S-1-5-21-1-2-3-1002")
        ];

        // Act
        var summary = SecurityAuditAggregator.Summarize(events, TimeSpan.FromDays(1));

        // Assert
        Assert.Equal(2, summary.FailedLogons);
        Assert.Equal(1, summary.RemoteLogons);
        Assert.Equal(1, summary.PrivilegeUses);
        Assert.Equal(1, summary.AccountChanges);
        Assert.Equal("Added to a local group", Assert.Single(summary.AccountChangeList).Change);
    }

    [Fact]
    public void Summarize_PrivilegedSystemAndMachineAccounts_LeavesOnlyPeople()
    {
        // Arrange
        SecurityEvent[] events =
        [
            Privileged("SYSTEM", "S-1-5-18"),
            Privileged("WORKSTATION01$"),
            Privileged("DWM-1"),
            Privileged("UMFD-0"),
            Privileged("NETWORK SERVICE", "S-1-5-20"),
            Privileged("alice")
        ];

        // Act
        var summary = SecurityAuditAggregator.Summarize(events, TimeSpan.FromDays(1));

        // Assert
        Assert.Equal("alice", Assert.Single(summary.PrivilegeUseList).Account);
    }

    [Fact]
    public void Summarize_FailedLogons_RanksAccountsAndAddressesIgnoringDashes()
    {
        // Arrange
        SecurityEvent[] events =
        [
            Failed("admin", "203.0.113.7", 0),
            Failed("admin", "203.0.113.7", 1),
            Failed("Admin", "198.51.100.2", 2),
            Failed("bob", "-", 3)
        ];

        // Act
        var summary = SecurityAuditAggregator.Summarize(events, TimeSpan.FromDays(1));

        // Assert
        Assert.Equal([new NameCount("PC\\admin", 3), new NameCount("PC\\bob", 1)], summary.TopFailedAccounts);
        Assert.Equal([new NameCount("203.0.113.7", 2), new NameCount("198.51.100.2", 1)], summary.TopFailedAddresses);
    }

    [Fact]
    public void Summarize_ShortPeriod_CountsFailedLogonsPerHour()
    {
        // Arrange
        SecurityEvent[] events = [Failed("a", null, 5), Failed("a", null, 50), Failed("a", null, 70)];

        // Act
        var summary = SecurityAuditAggregator.Summarize(events, TimeSpan.FromDays(1));

        // Assert
        Assert.True(summary.IsHourly);
        Assert.Equal([2, 1], summary.FailedLogonsOverTime.Select(p => p.Count));
        Assert.Equal(T0, summary.FailedLogonsOverTime[0].Time);
    }

    [Fact]
    public void Summarize_LongPeriod_CountsFailedLogonsPerDay()
    {
        // Arrange
        SecurityEvent[] events = [Failed("a", null, 0), Failed("a", null, 600), Failed("a", null, 60 * 30)];

        // Act
        var summary = SecurityAuditAggregator.Summarize(events, TimeSpan.FromDays(30));

        // Assert
        Assert.False(summary.IsHourly);
        Assert.Equal([2, 1], summary.FailedLogonsOverTime.Select(p => p.Count));
        Assert.Equal(T0.Date, summary.FailedLogonsOverTime[0].Time);
    }
}
