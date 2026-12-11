using Trex.Domain.Llm;

namespace Trex.Infrastructure.Llm;

public sealed class BudgetPolicyRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid EngagementId { get; set; }

    public long EngagementTokenCap { get; set; }

    public long EngagementTurnCap { get; set; }

    public long WorkerTokenCap { get; set; }

    public long WorkerTurnCap { get; set; }

    public int WrapUpThresholdPercent { get; set; }

    public long Revision { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public string UpdatedBy { get; set; } = string.Empty;

    public static BudgetPolicyRecord FromDomain(BudgetPolicy policy) => new()
    {
        TenantId = policy.TenantId,
        EngagementId = policy.EngagementId,
        EngagementTokenCap = policy.EngagementTokenCap,
        EngagementTurnCap = policy.EngagementTurnCap,
        WorkerTokenCap = policy.WorkerTokenCap,
        WorkerTurnCap = policy.WorkerTurnCap,
        WrapUpThresholdPercent = policy.WrapUpThresholdPercent,
        Revision = policy.Revision,
        UpdatedAtUtc = policy.UpdatedAtUtc,
        UpdatedBy = policy.UpdatedBy
    };

    public BudgetPolicy ToDomain() => BudgetPolicy.Rehydrate(
        TenantId,
        EngagementId,
        EngagementTokenCap,
        EngagementTurnCap,
        WorkerTokenCap,
        WorkerTurnCap,
        WrapUpThresholdPercent,
        Revision,
        UpdatedAtUtc,
        UpdatedBy);
}

public sealed class BudgetUsageRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid EngagementId { get; set; }

    public BudgetScope Scope { get; set; }

    public string WorkerId { get; set; } = string.Empty;

    public long TokenCap { get; set; }

    public long TurnCap { get; set; }

    public long TokensUsed { get; set; }

    public long TurnsUsed { get; set; }

    public BudgetUsage ToDomain() => new(Scope, WorkerId, TokenCap, TurnCap, TokensUsed, TurnsUsed);
}

public sealed class BudgetReservationRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid Id { get; set; }

    public Guid EngagementId { get; set; }

    public string WorkerId { get; set; } = string.Empty;

    public string IntentId { get; set; } = string.Empty;

    public long EstimatedTokens { get; set; }

    public long? ActualTokens { get; set; }

    public bool IsEstimated { get; set; }

    public BudgetReservationStatus Status { get; set; }

    public DateTimeOffset ReservedAtUtc { get; set; }

    public DateTimeOffset? ReconciledAtUtc { get; set; }
}