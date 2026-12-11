using Trex.Domain.Graph;

namespace Trex.Domain.Agent;

/// <summary>Durable planning run keyed by goal + graph version for idempotent replanning.</summary>
public sealed class Plan
{
    private Plan(
        string tenantId,
        Guid engagementId,
        Guid id,
        string planKey,
        string goal,
        string graphVersion,
        string rationale,
        string modelProvider,
        DateTimeOffset createdAtUtc)
    {
        TenantId = tenantId;
        EngagementId = engagementId;
        Id = id;
        PlanKey = planKey;
        Goal = goal;
        GraphVersion = graphVersion;
        Rationale = rationale;
        ModelProvider = modelProvider;
        CreatedAtUtc = createdAtUtc;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public Guid Id { get; }

    public string PlanKey { get; }

    public string Goal { get; }

    public string GraphVersion { get; }

    public string Rationale { get; }

    public string ModelProvider { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public static Plan Create(
        string tenantId,
        Guid engagementId,
        string planKey,
        string goal,
        string graphVersion,
        string rationale,
        string modelProvider,
        DateTimeOffset createdAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(planKey, nameof(planKey));
        ArgumentException.ThrowIfNullOrWhiteSpace(goal, nameof(goal));
        ArgumentException.ThrowIfNullOrWhiteSpace(graphVersion, nameof(graphVersion));
        ArgumentException.ThrowIfNullOrWhiteSpace(rationale, nameof(rationale));
        ArgumentException.ThrowIfNullOrWhiteSpace(modelProvider, nameof(modelProvider));

        if (planKey.Length > 300 || goal.Length > 1000 || rationale.Length > 2000)
        {
            throw new ArgumentException("Plan text is too long.");
        }

        var id = GraphIdentity.Create(tenantId, engagementId.ToString("D"), "plan", planKey);
        return new Plan(
            tenantId.Trim(),
            engagementId,
            id,
            planKey.Trim(),
            goal.Trim(),
            graphVersion.Trim(),
            rationale.Trim(),
            modelProvider.Trim(),
            createdAtUtc.ToUniversalTime());
    }

    public static Plan Rehydrate(
        string tenantId,
        Guid engagementId,
        Guid id,
        string planKey,
        string goal,
        string graphVersion,
        string rationale,
        string modelProvider,
        DateTimeOffset createdAtUtc) =>
        new(tenantId, engagementId, id, planKey, goal, graphVersion, rationale, modelProvider, createdAtUtc.ToUniversalTime());
}