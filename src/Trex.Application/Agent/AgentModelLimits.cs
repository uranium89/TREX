namespace Trex.Application.Agent;

/// <summary>
/// Output bounds shared by every agent model request. A request must both set
/// <see cref="MaxOutputTokens"/> and reserve at least that many tokens so a single
/// response can never outrun its budget reservation.
/// </summary>
public static class AgentModelLimits
{
    /// <summary>Hard cap on output tokens for one planner or worker model call.</summary>
    public const int MaxOutputTokens = 1024;
}