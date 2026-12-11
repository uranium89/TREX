using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>
/// Creates, approves, and supersedes versioned Rules of Engagement records. Approved
/// versions are never edited: an amendment is a new draft version with its own approval.
/// </summary>
public sealed class RoeService
{
    private readonly IRoeRepository _roeRepository;
    private readonly IEngagementRepository _engagementRepository;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public RoeService(
        IRoeRepository roeRepository,
        IEngagementRepository engagementRepository,
        AuditService audit,
        IClock clock)
    {
        _roeRepository = roeRepository ?? throw new ArgumentNullException(nameof(roeRepository));
        _engagementRepository = engagementRepository ?? throw new ArgumentNullException(nameof(engagementRepository));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<RulesOfEngagement> CreateDraftAsync(
        string tenantId,
        Guid engagementId,
        RoeContent content,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(actor);

        var engagement = await _engagementRepository
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(tenantId, engagementId);

        if (EngagementStateMachine.IsTerminal(engagement.State))
        {
            throw new InvalidOperationException(
                $"Cannot create a Rules of Engagement for a {engagement.State} engagement.");
        }

        var latest = await _roeRepository
            .FindLatestAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        if (latest?.Status == RoeStatus.Draft)
        {
            throw new RoeDraftPendingException(engagementId, latest.Version);
        }

        var version = latest is null ? 1 : latest.Version + 1;
        var roe = RulesOfEngagement.CreateDraft(
            tenantId,
            engagementId,
            version,
            latest?.Version,
            content.AuthorizingParty,
            content.DocumentHash,
            content.SignatureMetadata,
            content.ValidFromUtc,
            content.ValidUntilUtc,
            content.TimeZoneId,
            content.AllowRules,
            content.DenyRules,
            content.PermittedActionClasses,
            content.RateLimits,
            actor.Id,
            _clock.UtcNow);

        await _audit.AppendAsync(
            Audit(roe, actor, correlationId, _clock.UtcNow, "roe.created", $"RoE v{version} created as a draft."),
            cancellationToken).ConfigureAwait(false);

        await _roeRepository.AddAsync(roe, cancellationToken).ConfigureAwait(false);
        return roe;
    }

    public async Task<RulesOfEngagement> ApproveAsync(
        string tenantId,
        Guid engagementId,
        int version,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var roe = await _roeRepository
            .FindAsync(tenantId, engagementId, version, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new RoeNotFoundException(tenantId, engagementId, version);

        if (roe.Status != RoeStatus.Draft)
        {
            throw new InvalidRoeStateException(roe.Status, "approve");
        }

        var current = await _roeRepository
            .FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        // Validate and persist the new approval before retiring the old one. A self-approval
        // attempt or a failed save must not leave the engagement without a current approval.
        var expectedRevision = roe.Revision;
        roe.Approve(actor.Id, actor.Category, _clock.UtcNow, correlationId);

        await _audit.AppendAsync(
            Audit(roe, actor, correlationId, _clock.UtcNow, "roe.approved", $"RoE v{roe.Version} approved."),
            cancellationToken).ConfigureAwait(false);

        await _roeRepository.SaveAsync(roe, expectedRevision, cancellationToken).ConfigureAwait(false);

        if (current is not null && current.Id != roe.Id)
        {
            var previousRevision = current.Revision;
            current.Supersede();
            await _audit.AppendAsync(
                Audit(
                    current,
                    actor,
                    correlationId,
                    _clock.UtcNow,
                    "roe.superseded",
                    $"RoE v{current.Version} superseded by v{roe.Version}."),
                cancellationToken).ConfigureAwait(false);
            await _roeRepository
                .SaveAsync(current, previousRevision, cancellationToken)
                .ConfigureAwait(false);
        }

        return roe;
    }

    public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _roeRepository.FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken);

    public async Task<IEngagementAuthorization?> GetAuthorizationAsync(
        string tenantId,
        Guid engagementId,
        DateTimeOffset instant,
        CancellationToken cancellationToken = default)
    {
        var current = await FindCurrentApprovedAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        return current is not null && current.IsValidAt(instant) ? current : null;
    }

    public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _roeRepository.ListAsync(tenantId, engagementId, cancellationToken);

    private static AuditEntryDraft Audit(
        RulesOfEngagement roe,
        ActorContext actor,
        string correlationId,
        DateTimeOffset occurredAtUtc,
        string action,
        string reason) => new()
        {
            TenantId = roe.TenantId,
            EngagementId = roe.EngagementId.ToString("D"),
            ActorId = actor.Id,
            ActorCategory = actor.Category,
            Action = action,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            Outcome = AuditOutcome.Allowed,
            Reason = reason
        };
}