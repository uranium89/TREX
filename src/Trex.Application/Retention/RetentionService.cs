using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Identity;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Application.Retention;

public sealed record RetentionPolicy
{
    public int EvidenceDays { get; init; } = 365;

    public int FindingsDays { get; init; } = 730;

    public int EngagementsDays { get; init; } = 2555;

    public RetentionPolicy Validate()
    {
        ValidateDays(EvidenceDays, nameof(EvidenceDays));
        ValidateDays(FindingsDays, nameof(FindingsDays));
        ValidateDays(EngagementsDays, nameof(EngagementsDays));
        return this;
    }

    public static RetentionPolicy Default { get; } = new();

    private static void ValidateDays(int days, string name)
    {
        if (days is < 1 or > 36500)
        {
            throw new ArgumentOutOfRangeException(
                name, "Retention days must be between 1 and 36500.");
        }
    }
}

public enum LegalHoldScope
{
    Tenant,
    Engagement
}

public sealed record LegalHold
{
    private LegalHold() { }

    public Guid Id { get; private init; }
    public string TenantId { get; private init; } = string.Empty;
    public LegalHoldScope Scope { get; private init; }
    public Guid? EngagementId { get; private init; }
    public string Reason { get; private init; } = string.Empty;
    public string PlacedBy { get; private init; } = string.Empty;
    public DateTimeOffset PlacedAtUtc { get; private init; }
    public string? ReleasedBy { get; private init; }
    public DateTimeOffset? ReleasedAtUtc { get; private init; }

    public bool IsActive => ReleasedAtUtc is null;

    public bool Covers(Guid engagementId) =>
        Scope == LegalHoldScope.Tenant
        || (Scope == LegalHoldScope.Engagement && EngagementId == engagementId);

    public LegalHold Release(string actorId, DateTimeOffset releasedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        if (!IsActive)
        {
            return this;
        }

        return new LegalHold
        {
            Id = Id,
            TenantId = TenantId,
            Scope = Scope,
            EngagementId = EngagementId,
            Reason = Reason,
            PlacedBy = PlacedBy,
            PlacedAtUtc = PlacedAtUtc,
            ReleasedBy = actorId.Trim(),
            ReleasedAtUtc = releasedAtUtc.ToUniversalTime()
        };
    }

    public static LegalHold Create(
        Guid id,
        string tenantId,
        LegalHoldScope scope,
        Guid? engagementId,
        string reason,
        string placedBy,
        DateTimeOffset placedAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(placedBy);
        if (!Enum.IsDefined(scope))
        {
            throw new ArgumentException("Unknown legal-hold scope.", nameof(scope));
        }

        if (scope == LegalHoldScope.Engagement
            && (engagementId is null || engagementId == Guid.Empty))
        {
            throw new ArgumentException("An engagement hold requires an engagement id.");
        }

        return new LegalHold
        {
            Id = id,
            TenantId = tenantId.Trim(),
            Scope = scope,
            EngagementId = scope == LegalHoldScope.Engagement ? engagementId : null,
            Reason = reason.Trim(),
            PlacedBy = placedBy.Trim(),
            PlacedAtUtc = placedAtUtc.ToUniversalTime()
        };
    }

    public static LegalHold Rehydrate(
        Guid id,
        string tenantId,
        LegalHoldScope scope,
        Guid? engagementId,
        string reason,
        string placedBy,
        DateTimeOffset placedAtUtc,
        string? releasedBy,
        DateTimeOffset? releasedAtUtc) =>
        new()
        {
            Id = id,
            TenantId = tenantId,
            Scope = scope,
            EngagementId = engagementId,
            Reason = reason,
            PlacedBy = placedBy,
            PlacedAtUtc = placedAtUtc.ToUniversalTime(),
            ReleasedBy = releasedBy,
            ReleasedAtUtc = releasedAtUtc?.ToUniversalTime()
        };
}

public sealed record RetentionRunResult(
    int EvidenceDeleted,
    int FindingsDeleted,
    int EngagementsDeleted,
    int ActiveHolds,
    bool Skipped,
    DateTimeOffset RanAtUtc);

public interface IRetentionStore
{
    Task<RetentionPolicy?> FindPolicyAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task SavePolicyAsync(
        string tenantId,
        RetentionPolicy policy,
        DateTimeOffset updatedAtUtc,
        string updatedBy,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LegalHold>> ListHoldsAsync(
        string tenantId,
        CancellationToken cancellationToken = default);

    Task AddHoldAsync(LegalHold hold, CancellationToken cancellationToken = default);

    Task SaveHoldAsync(LegalHold hold, CancellationToken cancellationToken = default);

    Task<int> DeleteEvidenceAsync(
        string tenantId,
        DateTimeOffset cutoff,
        IReadOnlySet<Guid> excludedEngagementIds,
        CancellationToken cancellationToken = default);

    Task<int> DeleteFindingsAsync(
        string tenantId,
        DateTimeOffset cutoff,
        IReadOnlySet<Guid> excludedEngagementIds,
        CancellationToken cancellationToken = default);

    Task<int> DeleteEngagementsAsync(
        string tenantId,
        DateTimeOffset cutoff,
        IReadOnlySet<Guid> excludedEngagementIds,
        CancellationToken cancellationToken = default);
}

public sealed class RetentionService
{
    private readonly IRetentionStore _store;
    private readonly AuditService _audit;
    private readonly IClock _clock;
    private readonly ITenantContext? _tenant;

    public RetentionService(
        IRetentionStore store,
        AuditService audit,
        IClock clock,
        ITenantContext? tenant = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tenant = tenant;
    }

    public async Task SetPolicyAsync(
        string tenantId,
        RetentionPolicy policy,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, tenantId);
        policy.Validate();

        var now = _clock.UtcNow;
        await _store.SavePolicyAsync(tenantId, policy, now, actor.Id, cancellationToken)
            .ConfigureAwait(false);
        await AuditAsync(
            tenantId, actor, "retention.policy.changed",
            $"Retention changed: evidence={policy.EvidenceDays}d, findings={policy.FindingsDays}d, "
            + $"engagements={policy.EngagementsDays}d.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
    }

    public Task<RetentionPolicy?> GetPolicyAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        _store.FindPolicyAsync(tenantId, cancellationToken);

    public async Task<LegalHold> PlaceHoldAsync(
        string tenantId,
        LegalHoldScope scope,
        Guid? engagementId,
        string reason,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, tenantId);
        var hold = LegalHold.Create(
            Guid.NewGuid(), tenantId, scope, engagementId, reason, actor.Id, _clock.UtcNow);
        await _store.AddHoldAsync(hold, cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId, actor, "retention.hold.placed",
            $"Legal hold {hold.Id:D} placed ({scope}). {hold.Reason}",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return hold;
    }

    public async Task<LegalHold> ReleaseHoldAsync(
        string tenantId,
        Guid holdId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, tenantId);
        var holds = await _store.ListHoldsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var hold = holds.FirstOrDefault(item => item.Id == holdId)
            ?? throw new InvalidOperationException("Legal hold does not exist.");
        var released = hold.Release(actor.Id, _clock.UtcNow);
        await _store.SaveHoldAsync(released, cancellationToken).ConfigureAwait(false);
        await AuditAsync(
            tenantId, actor, "retention.hold.released",
            $"Legal hold {hold.Id:D} released.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return released;
    }

    /// <summary>
    /// Idempotent expiry run. A tenant-wide hold blocks the run; an engagement hold excludes
    /// only that engagement. Every run is audited with counts.
    /// </summary>
    public async Task<RetentionRunResult> RunAsync(
        string tenantId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        TenantGuard.Ensure(_tenant, tenantId);

        var now = _clock.UtcNow;
        var policy = await _store.FindPolicyAsync(tenantId, cancellationToken)
            .ConfigureAwait(false) ?? RetentionPolicy.Default;
        var holds = await _store.ListHoldsAsync(tenantId, cancellationToken).ConfigureAwait(false);
        var active = holds.Where(hold => hold.IsActive).ToArray();
        if (active.Any(hold => hold.Scope == LegalHoldScope.Tenant))
        {
            await AuditAsync(
                tenantId, actor, "retention.run.skipped",
                "Retention skipped because a tenant-wide legal hold is active.",
                correlationId, AuditOutcome.Denied, cancellationToken).ConfigureAwait(false);
            return new RetentionRunResult(0, 0, 0, active.Length, Skipped: true, now);
        }

        var excluded = active
            .Where(hold => hold.Scope == LegalHoldScope.Engagement)
            .Select(hold => hold.EngagementId!.Value)
            .ToHashSet();
        var evidenceCutoff = now.AddDays(-policy.EvidenceDays);
        var findingsCutoff = now.AddDays(-policy.FindingsDays);
        var engagementsCutoff = now.AddDays(-policy.EngagementsDays);

        var evidence = await _store
            .DeleteEvidenceAsync(tenantId, evidenceCutoff, excluded, cancellationToken)
            .ConfigureAwait(false);
        var findings = await _store
            .DeleteFindingsAsync(tenantId, findingsCutoff, excluded, cancellationToken)
            .ConfigureAwait(false);
        var engagements = await _store
            .DeleteEngagementsAsync(tenantId, engagementsCutoff, excluded, cancellationToken)
            .ConfigureAwait(false);

        await AuditAsync(
            tenantId, actor, "retention.run",
            $"Retention deleted evidence={evidence}, findings={findings}, engagements={engagements}; "
            + $"activeHolds={active.Length}.",
            correlationId, AuditOutcome.Allowed, cancellationToken).ConfigureAwait(false);
        return new RetentionRunResult(evidence, findings, engagements, active.Length, false, now);
    }

    private Task<AuditEntry> AuditAsync(
        string tenantId,
        ActorContext actor,
        string action,
        string reason,
        string correlationId,
        AuditOutcome outcome,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = outcome,
                Reason = reason
            },
            cancellationToken);
}