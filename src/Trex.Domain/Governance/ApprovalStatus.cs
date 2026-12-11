namespace Trex.Domain.Governance;

/// <summary>Lifecycle of an individual action approval.</summary>
public enum ApprovalStatus
{
    Pending,
    Approved,
    Denied,
    Consumed,
    Expired
}