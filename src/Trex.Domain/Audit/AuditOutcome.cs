namespace Trex.Domain.Audit;

/// <summary>Outcome recorded for an audited action or decision.</summary>
public enum AuditOutcome
{
    Recorded,
    Allowed,
    Denied,
    ApprovalRequired
}