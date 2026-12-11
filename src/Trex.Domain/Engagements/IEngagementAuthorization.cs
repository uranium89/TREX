namespace Trex.Domain.Engagements;

/// <summary>
/// The approved authorization an engagement consumes. Issue #15 supplies the immutable
/// Rules of Engagement implementation; this contract keeps the state machine independent of
/// its storage.
/// </summary>
public interface IEngagementAuthorization
{
    string AuthorizationReference { get; }

    bool IsValidAt(DateTimeOffset instant);
}