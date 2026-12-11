using Trex.Domain.Audit;

namespace Trex.Domain.Governance;

/// <summary>
/// Immutable per-engagement action policy. Every action class must be configured; a missing
/// class or a policy lookup failure resolves to Forbid. Updates create a new version and are
/// audited by the application service.
/// </summary>
public sealed class ActionPolicy
{
    private const int MaxTenantIdLength = 64;
    private const int MaxActorIdLength = 200;
    private readonly IReadOnlyDictionary<ActionClass, ApprovalMode> _modes;

    private ActionPolicy(
        string tenantId,
        Guid engagementId,
        int version,
        long revision,
        IReadOnlyDictionary<ActionClass, ApprovalMode> modes,
        DateTimeOffset updatedAtUtc,
        string updatedBy)
    {
        TenantId = tenantId;
        EngagementId = engagementId;
        Version = version;
        Revision = revision;
        _modes = modes;
        UpdatedAtUtc = updatedAtUtc;
        UpdatedBy = updatedBy;
    }

    public string TenantId { get; }

    public Guid EngagementId { get; }

    public int Version { get; }

    /// <summary>Optimistic concurrency token for policy updates.</summary>
    public long Revision { get; }

    public IReadOnlyDictionary<ActionClass, ApprovalMode> Modes => _modes;

    public DateTimeOffset UpdatedAtUtc { get; }

    public string UpdatedBy { get; }

    public static ActionPolicy Create(
        string tenantId,
        Guid engagementId,
        IReadOnlyDictionary<ActionClass, ApprovalMode> modes,
        DateTimeOffset createdAtUtc,
        string actorId)
    {
        ValidateTenantAndActor(tenantId, actorId);
        var validated = ValidateModes(modes);

        return new ActionPolicy(
            tenantId.Trim(),
            engagementId,
            1,
            0,
            validated,
            createdAtUtc.ToUniversalTime(),
            actorId.Trim());
    }

    public static ActionPolicy Rehydrate(
        string tenantId,
        Guid engagementId,
        int version,
        long revision,
        IReadOnlyDictionary<ActionClass, ApprovalMode> modes,
        DateTimeOffset updatedAtUtc,
        string updatedBy) =>
        new(
            tenantId,
            engagementId,
            version,
            revision,
            modes,
            updatedAtUtc.ToUniversalTime(),
            updatedBy);

    public ActionPolicy Update(
        IReadOnlyDictionary<ActionClass, ApprovalMode> modes,
        DateTimeOffset updatedAtUtc,
        string actorId)
    {
        ValidateTenantAndActor(TenantId, actorId);
        var validated = ValidateModes(modes);

        return new ActionPolicy(
            TenantId,
            EngagementId,
            Version + 1,
            Revision + 1,
            validated,
            updatedAtUtc.ToUniversalTime(),
            actorId.Trim());
    }

    /// <summary>Unknown classes fail closed to Forbid.</summary>
    public ApprovalMode ModeFor(ActionClass actionClass) =>
        _modes.TryGetValue(actionClass, out var mode) ? mode : ApprovalMode.Forbid;

    internal static Dictionary<ActionClass, ApprovalMode> ValidateModes(
        IReadOnlyDictionary<ActionClass, ApprovalMode> modes)
    {
        ArgumentNullException.ThrowIfNull(modes);

        var required = Enum.GetValues<ActionClass>().ToHashSet();
        var actual = modes.Keys.ToHashSet();

        if (!required.SetEquals(actual))
        {
            var missing = required.Except(actual).Select(value => value.ToString());
            var unknown = actual.Except(required).Select(value => value.ToString());
            throw new ArgumentException(
                $"Action policy must configure every action class. Missing: [{string.Join(", ", missing)}]; "
                + $"unknown: [{string.Join(", ", unknown)}].",
                nameof(modes));
        }

        foreach (var mode in modes.Values)
        {
            if (!Enum.IsDefined(mode))
            {
                throw new ArgumentException("Unknown approval mode.", nameof(modes));
            }
        }

        return new Dictionary<ActionClass, ApprovalMode>(modes);
    }

    private static void ValidateTenantAndActor(string tenantId, string actorId)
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
    }
}