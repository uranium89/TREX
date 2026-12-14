using Trex.Domain.Engagements;

namespace Trex.Application.Agent;

/// <summary>Configuration for the autonomous engagement runner. Off by default.</summary>
public sealed record AssessmentRunnerOptions
{
    public bool Enabled { get; init; }

    public int PollIntervalSeconds { get; init; } = 5;

    /// <summary>
    /// Builds a bounded baseline web plan when no LLM provider is configured. Every tool still
    /// goes through the governed dispatcher, scope, RoE, policy, and allowlist checks.
    /// </summary>
    public bool AllowDeterministicFallback { get; init; } = true;

    public AssessmentRunnerOptions Validate()
    {
        if (PollIntervalSeconds is < 1 or > 300)
        {
            throw new InvalidOperationException(
                "AssessmentRunner:PollIntervalSeconds must be between 1 and 300.");
        }

        return this;
    }
}

public enum RunnerCycleStatus
{
    Completed,
    NoWork,
    Blocked,
    Failed
}

public sealed record RunnerCycleSummary(
    Guid EngagementId,
    EngagementState State,
    RunnerCycleStatus Status,
    string Reason,
    int PlannedIntents,
    int ExecutedIntents,
    int CompletedIntents,
    int FailedIntents,
    int CapturedFlows,
    int ProposedFindings,
    DateTimeOffset CompletedAtUtc);

public sealed record RunnerStatusView(
    Guid EngagementId,
    EngagementState State,
    int PendingIntents,
    int RunningIntents,
    int CompletedIntents,
    int FailedIntents,
    int CapturedFlowsCount,
    int ProposedFindingsCount,
    DateTimeOffset? LastActivityAtUtc);