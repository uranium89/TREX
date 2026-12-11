namespace Trex.Domain.Governance;

/// <summary>Per-engagement treatment of an action class.</summary>
public enum ApprovalMode
{
    AutoAllow,
    RequireApproval,
    Forbid
}