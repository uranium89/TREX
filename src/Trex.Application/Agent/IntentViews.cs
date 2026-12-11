using Trex.Domain.Agent;
using Trex.Domain.Governance;

namespace Trex.Application.Agent;

public sealed record IntentView(
    Guid Id,
    Guid PlanId,
    IntentKind Kind,
    string Goal,
    string? TargetHost,
    int? TargetPort,
    string? ActionName,
    ActionClass? ActionClass,
    IntentStatus Status,
    IntentPolicyOutcome PolicyOutcome,
    int Attempts,
    string? ClaimedBy,
    DateTimeOffset? ClaimedAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);