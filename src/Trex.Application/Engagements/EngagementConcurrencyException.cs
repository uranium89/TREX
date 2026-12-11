namespace Trex.Application.Engagements;

/// <summary>
/// Raised when another writer changed the engagement between load and save. The caller must
/// reload and re-evaluate; it must not retry the transition blindly.
/// </summary>
public sealed class EngagementConcurrencyException : Exception
{
    public EngagementConcurrencyException(Guid engagementId)
        : base($"Engagement '{engagementId}' was modified concurrently; reload before retrying.")
    {
        EngagementId = engagementId;
    }

    public EngagementConcurrencyException(Guid engagementId, Exception innerException)
        : base(
            $"Engagement '{engagementId}' was modified concurrently; reload before retrying.",
            innerException)
    {
        EngagementId = engagementId;
    }

    public Guid EngagementId { get; }
}