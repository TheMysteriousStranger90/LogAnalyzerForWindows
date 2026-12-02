namespace LogAnalyzerForWindows.Models;

/// <summary>
/// One security audit event with the fields the security dashboard shows. Unset fields are null.
/// </summary>
/// <param name="Account">The account the event is about (the target; for privileges, the subject).</param>
/// <param name="Member">For group changes: the account added to the group (<see cref="Account"/> is the group).</param>
/// <param name="ChangedBy">For account changes: who made the change.</param>
internal sealed record SecurityEvent(
    SecurityEventKind Kind,
    int EventId,
    DateTime Time,
    string? Account = null,
    string? Domain = null,
    string? AccountSid = null,
    string? IpAddress = null,
    string? Workstation = null,
    string? Status = null,
    string? Member = null,
    string? ChangedBy = null)
{
    /// <summary>DOMAIN\account, or just the account when there is no domain.</summary>
    public string? QualifiedAccount =>
        string.IsNullOrWhiteSpace(Domain) || Domain == "-" ? Account : $"{Domain}\\{Account}";

    /// <summary>What happened, for account changes.</summary>
    public string Change => EventId switch
    {
        4720 => "Account created",
        4722 => "Account enabled",
        4724 => "Password reset",
        4725 => "Account disabled",
        4726 => "Account deleted",
        4728 => "Added to a global group",
        4732 => "Added to a local group",
        4756 => "Added to a universal group",
        4740 => "Account locked out",
        4719 => "Audit policy changed",
        1102 => "Security log cleared",
        _ => $"Event {EventId}"
    };
}
