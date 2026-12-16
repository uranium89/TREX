using System.Text.Json.Serialization;

using Trex.Application.Serialization;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Application.Governance.Contracts;

/// <summary>
/// Presentation boundary contracts shared by the API and web client. RoE document hashes,
/// signature metadata, credentials, and raw target payloads are deliberately not exposed.
/// </summary>
public sealed record EngagementListItem(
    Guid Id,
    string Name,
    EngagementState State,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    Guid? TemplateId,
    int? TemplateVersion);

public sealed record EngagementDetailView(
    Guid Id,
    string Name,
    EngagementState State,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    Guid? TemplateId,
    int? TemplateVersion,
    RoeSummary? ApprovedRoe,
    ActionPolicySummary? ActionPolicy,
    BudgetSummary? Budget,
    StopSummary? Stop,
    IReadOnlyList<ApprovalSummary> PendingApprovals,
    string? TargetUrl = null);

public sealed record RoeSummary(
    Guid Id,
    int Version,
    int? AmendsVersion,
    RoeStatus Status,
    string AuthorizingParty,
    DateTimeOffset ValidFromUtc,
    DateTimeOffset ValidUntilUtc,
    string TimeZoneId,
    IReadOnlyList<string> AllowRules,
    IReadOnlyList<string> DenyRules,
    IReadOnlyList<ActionClass> PermittedActionClasses,
    IReadOnlyList<RateLimitSummary> RateLimits,
    string CreatedBy,
    string? ApprovedBy,
    DateTimeOffset? ApprovedAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record RateLimitSummary(string Name, int MaxActions, TimeSpan Window);

public sealed record BudgetSummary(int MaxActions, int MaxTokens, int MaxDurationSeconds);

public sealed record ActionPolicySummary(
    int Version,
    string UpdatedBy,
    DateTimeOffset UpdatedAtUtc,
    IReadOnlyDictionary<ActionClass, ApprovalMode> Modes);

public sealed record StopSummary(
    StopScope Scope,
    bool IsStopped,
    string? Reason,
    string? StoppedBy,
    DateTimeOffset? StoppedAtUtc,
    string? ClearedBy,
    DateTimeOffset? ClearedAtUtc);

public sealed record ApprovalSummary(
    Guid Id,
    Guid EngagementId,
    string ActionName,
    ActionClass ActionClass,
    string TargetHost,
    int TargetPort,
    string RequestedBy,
    string RequestReason,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    ApprovalStatus Status,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason);

public sealed record AuditEntryView(
    long Sequence,
    string ActorId,
    string ActorCategory,
    string Action,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string Outcome,
    string? Reason);

public sealed record ScopeDecisionView(
    string Host,
    int Port,
    bool IsAllowed,
    string Reason,
    string? MatchedRule,
    IReadOnlyList<string> ResolvedAddresses,
    string? RoeReference,
    DateTimeOffset EvaluatedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record CreateEngagementRequest(string Name, Guid? TemplateId = null);

public sealed record TransitionRequest(string? Reason = null);

public sealed record CreateRoeRequest(
    string AuthorizingParty,
    string DocumentHash,
    string SignatureMetadata,
    [property: JsonConverter(typeof(OffsetRequiredDateTimeOffsetConverter))] DateTimeOffset ValidFromUtc,
    [property: JsonConverter(typeof(OffsetRequiredDateTimeOffsetConverter))] DateTimeOffset ValidUntilUtc,
    string TimeZoneId,
    IReadOnlyList<string> AllowRules,
    IReadOnlyList<string> DenyRules,
    IReadOnlyList<ActionClass> PermittedActionClasses,
    IReadOnlyList<RateLimitRequest> RateLimits);

public sealed record RateLimitRequest(string Name, int MaxActions, int WindowSeconds);

public sealed record ConfigureActionPolicyRequest(
    IReadOnlyDictionary<ActionClass, ApprovalMode> Modes);

public sealed record CreateApprovalRequest(
    string ActionName,
    ActionClass ActionClass,
    string TargetHost,
    int TargetPort,
    string Reason,
    DateTimeOffset ExpiresAtUtc);

public sealed record DecisionRequest(string? Reason = null);

public sealed record StopRequest(string Reason);

public sealed record ScopeEvaluationRequest(string Host, int Port);

public sealed record TemplateListItem(
    Guid Id,
    string Name,
    int Version,
    long Revision,
    IReadOnlyDictionary<ActionClass, ApprovalMode> ActionPolicyDefaults,
    int? BudgetMaxActions,
    int? BudgetMaxTokens,
    int? BudgetMaxDurationSeconds,
    IReadOnlyList<RateLimitSummary> RateLimits,
    IReadOnlyList<string> ToolProfiles);