using Trex.Domain.Agent;
using Trex.Domain.Governance;

namespace Trex.Infrastructure.Agent;

public sealed class PlanRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public Guid Id { get; set; }
    public string PlanKey { get; set; } = string.Empty;
    public string Goal { get; set; } = string.Empty;
    public string GraphVersion { get; set; } = string.Empty;
    public string Rationale { get; set; } = string.Empty;
    public string ModelProvider { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }

    public static PlanRecord FromDomain(Plan plan) => new()
    {
        TenantId = plan.TenantId,
        EngagementId = plan.EngagementId,
        Id = plan.Id,
        PlanKey = plan.PlanKey,
        Goal = plan.Goal,
        GraphVersion = plan.GraphVersion,
        Rationale = plan.Rationale,
        ModelProvider = plan.ModelProvider,
        CreatedAtUtc = plan.CreatedAtUtc
    };

    public Plan ToDomain() => Plan.Rehydrate(
        TenantId, EngagementId, Id, PlanKey, Goal, GraphVersion, Rationale, ModelProvider, CreatedAtUtc);
}

public sealed class IntentRecord
{
    public string TenantId { get; set; } = string.Empty;
    public Guid EngagementId { get; set; }
    public Guid Id { get; set; }
    public Guid PlanId { get; set; }
    public string DedupKey { get; set; } = string.Empty;
    public IntentKind Kind { get; set; }
    public string Goal { get; set; } = string.Empty;
    public string? TargetHost { get; set; }
    public int? TargetPort { get; set; }
    public string? ActionName { get; set; }
    public ActionClass? ActionClass { get; set; }
    public string Rationale { get; set; } = string.Empty;
    public IntentStatus Status { get; set; }
    public IntentPolicyOutcome PolicyOutcome { get; set; }
    public int Attempts { get; set; }
    public string? ClaimedBy { get; set; }
    public DateTimeOffset? ClaimedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long Revision { get; set; }

    public static IntentRecord FromDomain(Intent intent) => new()
    {
        TenantId = intent.TenantId,
        EngagementId = intent.EngagementId,
        Id = intent.Id,
        PlanId = intent.PlanId,
        DedupKey = intent.DedupKey,
        Kind = intent.Kind,
        Goal = intent.Goal,
        TargetHost = intent.TargetHost,
        TargetPort = intent.TargetPort,
        ActionName = intent.ActionName,
        ActionClass = intent.ActionClass,
        Rationale = intent.Rationale,
        Status = intent.Status,
        PolicyOutcome = intent.PolicyOutcome,
        Attempts = intent.Attempts,
        ClaimedBy = intent.ClaimedBy,
        ClaimedAtUtc = intent.ClaimedAtUtc,
        CreatedAtUtc = intent.CreatedAtUtc,
        UpdatedAtUtc = intent.UpdatedAtUtc,
        Revision = intent.Revision
    };

    public Intent ToDomain() => Intent.Rehydrate(
        TenantId,
        EngagementId,
        Id,
        PlanId,
        DedupKey,
        Kind,
        Goal,
        TargetHost,
        TargetPort,
        ActionName,
        ActionClass,
        Rationale,
        Status,
        PolicyOutcome,
        Attempts,
        ClaimedBy,
        ClaimedAtUtc,
        CreatedAtUtc,
        UpdatedAtUtc,
        Revision);
}