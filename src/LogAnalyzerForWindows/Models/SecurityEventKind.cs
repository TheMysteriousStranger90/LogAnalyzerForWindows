namespace LogAnalyzerForWindows.Models;

internal enum SecurityEventKind
{
    /// <summary>4625: an account failed to log on.</summary>
    FailedLogon,

    /// <summary>4624 with logon type 10: a remote desktop logon.</summary>
    RemoteLogon,

    /// <summary>4672: special (administrator-equivalent) privileges assigned to a logon.</summary>
    SpecialPrivileges,

    /// <summary>Accounts, group membership, lockouts, audit policy and log clearing.</summary>
    AccountChange
}
