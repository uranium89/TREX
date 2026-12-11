namespace Trex.Domain.Engagements;

/// <summary>Lifecycle states for an authorized engagement.</summary>
public enum EngagementState
{
    Draft,
    PendingApproval,
    Approved,
    Running,
    Paused,
    Completed,
    Aborted
}