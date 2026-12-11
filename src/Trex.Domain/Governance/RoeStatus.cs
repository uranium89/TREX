namespace Trex.Domain.Governance;

/// <summary>Lifecycle of one immutable Rules of Engagement version.</summary>
public enum RoeStatus
{
    Draft,
    Approved,
    Superseded
}