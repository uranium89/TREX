namespace Trex.Domain.Governance;

/// <summary>Whether a stop applies to every tenant/engagement or one engagement.</summary>
public enum StopScope
{
    Global,
    Engagement
}