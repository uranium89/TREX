namespace Trex.Domain.Llm;

/// <summary>
/// Token and turn caps for an engagement and for each worker run. Budgets bound spend but do
/// not grant authorization; every action still passes governance and scope checks.
/// </summary>
public sealed class BudgetPolicy
{
    private const int MaxTenantIdLength = 64;
    private const int MaxActorIdLength = 200;

    private BudgetPolicy(
        string tenantId,
        Guid engagementId,
        long engagementTokenCap,
        long engagementTurnCap,
        long workerTokenCap,
        long workerTurnCap,
        int wrapUpThresholdPercent,
        long revision,
        DateTimeOffset updatedAtUtc,
        string updatedBy)
    {
        TenantId = tenantId;
        EngagementId = engagementId;
        EngagementTokenCap = engagementTokenCap;
        EngagementTurnCap = engagementTurnCap;
        WorkerTokenCap = workerTokenCap;
        WorkerTurnCap = workerTurnCap;
        WrapUpThresholdPercent = wrapUpThresholdPercent;
        Revision = revision;
        UpdatedAtUtc = updatedAtUtc;
        UpdatedBy = updatedBy;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public long EngagementTokenCap { get; }

    public long EngagementTurnCap { get; }

    public long WorkerTokenCap { get; }

    public long WorkerTurnCap { get; }

    /// <summary>Percentage of remaining budget at which callers should wrap up.</summary>
    public int WrapUpThresholdPercent { get; }

    public long Revision { get; }

    public DateTimeOffset UpdatedAtUtc { get; }

    public string UpdatedBy { get; }

    public static BudgetPolicy Create(
        string tenantId,
        Guid engagementId,
        long engagementTokenCap,
        long engagementTurnCap,
        long workerTokenCap,
        long workerTurnCap,
        int wrapUpThresholdPercent,
        DateTimeOffset createdAtUtc,
        string actorId)
    {
        Validate(tenantId, engagementTokenCap, engagementTurnCap, workerTokenCap, workerTurnCap, wrapUpThresholdPercent, actorId);

        return new BudgetPolicy(
            tenantId.Trim(),
            engagementId,
            engagementTokenCap,
            engagementTurnCap,
            workerTokenCap,
            workerTurnCap,
            wrapUpThresholdPercent,
            revision: 0,
            createdAtUtc.ToUniversalTime(),
            actorId.Trim());
    }

    public static BudgetPolicy Rehydrate(
        string tenantId,
        Guid engagementId,
        long engagementTokenCap,
        long engagementTurnCap,
        long workerTokenCap,
        long workerTurnCap,
        int wrapUpThresholdPercent,
        long revision,
        DateTimeOffset updatedAtUtc,
        string updatedBy) =>
        new(
            tenantId,
            engagementId,
            engagementTokenCap,
            engagementTurnCap,
            workerTokenCap,
            workerTurnCap,
            wrapUpThresholdPercent,
            revision,
            updatedAtUtc.ToUniversalTime(),
            updatedBy);

    public BudgetPolicy Update(
        long engagementTokenCap,
        long engagementTurnCap,
        long workerTokenCap,
        long workerTurnCap,
        int wrapUpThresholdPercent,
        DateTimeOffset updatedAtUtc,
        string actorId)
    {
        Validate(TenantId, engagementTokenCap, engagementTurnCap, workerTokenCap, workerTurnCap, wrapUpThresholdPercent, actorId);

        return new BudgetPolicy(
            TenantId,
            EngagementId,
            engagementTokenCap,
            engagementTurnCap,
            workerTokenCap,
            workerTurnCap,
            wrapUpThresholdPercent,
            Revision + 1,
            updatedAtUtc.ToUniversalTime(),
            actorId.Trim());
    }

    private static void Validate(
        string tenantId,
        long engagementTokenCap,
        long engagementTurnCap,
        long workerTokenCap,
        long workerTurnCap,
        int wrapUpThresholdPercent,
        string actorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId, nameof(actorId));
        if (tenantId.Trim().Length > MaxTenantIdLength)
        {
            throw new ArgumentException("tenantId is too long.", nameof(tenantId));
        }

        if (actorId.Trim().Length > MaxActorIdLength)
        {
            throw new ArgumentException("actorId is too long.", nameof(actorId));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(engagementTokenCap, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(engagementTurnCap, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(workerTokenCap, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(workerTurnCap, 1);
        if (workerTokenCap > engagementTokenCap)
        {
            throw new ArgumentException(
                "Worker token cap cannot exceed the engagement token cap.",
                nameof(workerTokenCap));
        }

        if (workerTurnCap > engagementTurnCap)
        {
            throw new ArgumentException(
                "Worker turn cap cannot exceed the engagement turn cap.",
                nameof(workerTurnCap));
        }

        if (wrapUpThresholdPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(wrapUpThresholdPercent),
                "Wrap-up threshold must be between 0 and 100 percent.");
        }
    }
}