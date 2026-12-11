namespace Trex.Domain.Engagements;

/// <summary>Raised when a lifecycle action is not permitted from the current state.</summary>
public sealed class InvalidEngagementTransitionException : Exception
{
    public InvalidEngagementTransitionException(EngagementState from, EngagementTransitionKind kind)
        : base($"Engagement transition '{kind}' is not permitted from state '{from}'.")
    {
        From = from;
        Kind = kind;
    }

    public EngagementState From { get; }

    public EngagementTransitionKind Kind { get; }
}