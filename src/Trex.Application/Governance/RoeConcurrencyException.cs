namespace Trex.Application.Governance;

/// <summary>Raised when an RoE approval/supersession races another writer.</summary>
public sealed class RoeConcurrencyException : Exception
{
    public RoeConcurrencyException(Guid engagementId, int version, Exception innerException)
        : base(
            $"Rules of Engagement v{version} for engagement '{engagementId}' was modified concurrently.",
            innerException)
    {
        EngagementId = engagementId;
        Version = version;
    }

    public Guid EngagementId { get; }

    public int Version { get; }
}