namespace Trex.Domain.Engagements;

/// <summary>Explicit, validated lifecycle actions. Arbitrary state writes are not allowed.</summary>
public enum EngagementTransitionKind
{
    SubmitForApproval,
    Approve,
    ReturnForChanges,
    Start,
    Pause,
    Resume,
    Complete,
    Abort
}