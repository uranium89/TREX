namespace Trex.Application.Governance;

/// <summary>Raised when an action policy update races another writer.</summary>
public sealed class ActionPolicyConcurrencyException : Exception
{
    public ActionPolicyConcurrencyException(Guid engagementId, Exception innerException)
        : base($"Action policy for engagement '{engagementId}' was modified concurrently.", innerException)
    {
        EngagementId = engagementId;
    }

    public Guid EngagementId { get; }
}