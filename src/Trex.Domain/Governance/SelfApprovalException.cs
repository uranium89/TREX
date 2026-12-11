namespace Trex.Domain.Governance;

/// <summary>Raised when a requester attempts to approve their own action.</summary>
public sealed class SelfApprovalException : Exception
{
    public SelfApprovalException(string actorId)
        : base($"Actor '{actorId}' cannot approve their own action request.")
    {
        ActorId = actorId;
    }

    public string ActorId { get; }
}