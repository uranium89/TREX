namespace Trex.Application.Governance;

/// <summary>
/// Raised when a new RoE draft is requested while an earlier draft is still awaiting review.
/// Multiple parallel drafts would make "the approved version" ambiguous.
/// </summary>
public sealed class RoeDraftPendingException : Exception
{
    public RoeDraftPendingException(Guid engagementId, int version)
        : base($"Rules of Engagement v{version} is still a draft for engagement '{engagementId}'.")
    {
        EngagementId = engagementId;
        Version = version;
    }

    public Guid EngagementId { get; }

    public int Version { get; }
}