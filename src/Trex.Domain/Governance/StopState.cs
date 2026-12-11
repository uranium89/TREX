using Trex.Domain.Audit;

namespace Trex.Domain.Governance;

/// <summary>
/// Durable global or per-engagement stop state. A worker or model cannot set or clear it;
/// stops accept Human or System actors, while clearing requires a Human.
/// </summary>
public sealed class StopState
{
    public const string GlobalTenantId = "*";

    private const int MaxActorIdLength = 200;
    private const int MaxReasonLength = 1000;

    private StopState(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        bool isStopped,
        string? reason,
        string? stoppedBy,
        AuditActorCategory? stoppedByCategory,
        DateTimeOffset? stoppedAtUtc,
        string? clearedBy,
        DateTimeOffset? clearedAtUtc,
        long revision)
    {
        TenantId = tenantId;
        Scope = scope;
        EngagementId = engagementId;
        IsStopped = isStopped;
        Reason = reason;
        StoppedBy = stoppedBy;
        StoppedByCategory = stoppedByCategory;
        StoppedAtUtc = stoppedAtUtc;
        ClearedBy = clearedBy;
        ClearedAtUtc = clearedAtUtc;
        Revision = revision;
    }

    public string TenantId { get; }

    public StopScope Scope { get; }

    public Guid EngagementId { get; }

    public bool IsStopped { get; private set; }

    public string? Reason { get; private set; }

    public string? StoppedBy { get; private set; }

    public AuditActorCategory? StoppedByCategory { get; private set; }

    public DateTimeOffset? StoppedAtUtc { get; private set; }

    public string? ClearedBy { get; private set; }

    public DateTimeOffset? ClearedAtUtc { get; private set; }

    public long Revision { get; private set; }

    public static StopState Create(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        string actorId,
        AuditActorCategory actorCategory,
        string reason,
        DateTimeOffset stoppedAtUtc)
    {
        ValidateScope(tenantId, scope, engagementId);
        var state = new StopState(
            tenantId.Trim(),
            scope,
            engagementId,
            false,
            null,
            null,
            null,
            null,
            null,
            null,
            0);
        state.Stop(actorId, actorCategory, reason, stoppedAtUtc);
        return state;
    }

    public static StopState Rehydrate(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        bool isStopped,
        string? reason,
        string? stoppedBy,
        AuditActorCategory? stoppedByCategory,
        DateTimeOffset? stoppedAtUtc,
        string? clearedBy,
        DateTimeOffset? clearedAtUtc,
        long revision) =>
        new(
            tenantId,
            scope,
            engagementId,
            isStopped,
            reason,
            stoppedBy,
            stoppedByCategory,
            stoppedAtUtc?.ToUniversalTime(),
            clearedBy,
            clearedAtUtc?.ToUniversalTime(),
            revision);

    public void Stop(
        string actorId,
        AuditActorCategory actorCategory,
        string reason,
        DateTimeOffset stoppedAtUtc)
    {
        if (actorCategory is AuditActorCategory.Rule or AuditActorCategory.Model)
        {
            throw new StopAuthorizationException(
                "Engagement stops may only be requested by a human or an authorized system control.");
        }

        ValidateActor(actorId);
        ValidateReason(reason);

        IsStopped = true;
        Reason = reason.Trim();
        StoppedBy = actorId.Trim();
        StoppedByCategory = actorCategory;
        StoppedAtUtc = stoppedAtUtc.ToUniversalTime();
        ClearedBy = null;
        ClearedAtUtc = null;
        Revision++;
    }

    public void Clear(string actorId, AuditActorCategory actorCategory, DateTimeOffset clearedAtUtc)
    {
        if (actorCategory != AuditActorCategory.Human)
        {
            throw new StopAuthorizationException("Only a human may clear a stop state.");
        }

        ValidateActor(actorId);
        if (!IsStopped)
        {
            throw new StopAuthorizationException("The stop state is not active.");
        }

        IsStopped = false;
        ClearedBy = actorId.Trim();
        ClearedAtUtc = clearedAtUtc.ToUniversalTime();
        Revision++;
    }

    private static void ValidateScope(string tenantId, StopScope scope, Guid engagementId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId, nameof(tenantId));
        if (tenantId.Trim().Length > 64)
        {
            throw new ArgumentException("tenantId is too long.", nameof(tenantId));
        }

        if (scope == StopScope.Engagement && engagementId == Guid.Empty)
        {
            throw new ArgumentException("An engagement stop requires an engagement id.", nameof(engagementId));
        }

        if (scope == StopScope.Global && engagementId != Guid.Empty)
        {
            throw new ArgumentException("A global stop must not carry an engagement id.", nameof(engagementId));
        }
    }

    private static void ValidateActor(string actorId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId, nameof(actorId));
        if (actorId.Trim().Length > MaxActorIdLength)
        {
            throw new ArgumentException("actorId is too long.", nameof(actorId));
        }
    }

    private static void ValidateReason(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason, nameof(reason));
        if (reason.Trim().Length > MaxReasonLength)
        {
            throw new ArgumentException("Stop reason is too long.", nameof(reason));
        }
    }
}