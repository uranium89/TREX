using Trex.Domain.Governance;

namespace Trex.Infrastructure.Governance;

/// <summary>EF Core persistence shape for the current per-engagement action policy.</summary>
public sealed class ActionPolicyRecord
{
    public string TenantId { get; set; } = string.Empty;

    public Guid EngagementId { get; set; }

    public int Version { get; set; }

    public long Revision { get; set; }

    public string ModesJson { get; set; } = "{}";

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public string UpdatedBy { get; set; } = string.Empty;

    public static ActionPolicyRecord FromDomain(ActionPolicy policy) => new()
    {
        TenantId = policy.TenantId,
        EngagementId = policy.EngagementId,
        Version = policy.Version,
        Revision = policy.Revision,
        ModesJson = ActionPolicySerialization.SerializeModes(policy.Modes),
        UpdatedAtUtc = policy.UpdatedAtUtc,
        UpdatedBy = policy.UpdatedBy
    };

    public ActionPolicy ToDomain() => ActionPolicy.Rehydrate(
        TenantId,
        EngagementId,
        Version,
        Revision,
        ActionPolicySerialization.DeserializeModes(ModesJson),
        UpdatedAtUtc,
        UpdatedBy);
}