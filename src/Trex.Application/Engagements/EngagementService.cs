using Trex.Application.Audit;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;

namespace Trex.Application.Engagements;

/// <summary>
/// Orchestrates engagement lifecycle actions. State validity lives in the domain; this
/// service loads state, writes the audit record, and only then persists the transition so a
/// failed audit cannot leave an unaudited state change behind.
/// </summary>
public sealed class EngagementService
{
    private readonly IEngagementRepository _repository;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public EngagementService(
        IEngagementRepository repository,
        AuditService audit,
        IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public Task<Engagement> CreateAsync(
        string tenantId,
        string name,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default) =>
        CreateAsync(tenantId, name, actor, correlationId, null, null, cancellationToken);

    public async Task<Engagement> CreateAsync(
        string tenantId,
        string name,
        ActorContext actor,
        string correlationId,
        Guid? templateId,
        int? templateVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var now = _clock.UtcNow;
        var engagement = Engagement.Create(
            tenantId,
            name,
            actor.Id,
            actor.Category,
            now,
            correlationId,
            templateId: templateId,
            templateVersion: templateVersion);

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = engagement.TenantId,
                EngagementId = engagement.Id.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "engagement.created",
                OccurredAtUtc = now,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = templateId is null
                    ? $"Draft engagement '{engagement.Name}' created."
                    : $"Draft engagement '{engagement.Name}' created from template "
                        + $"'{templateId:D}' v{templateVersion}; authorization is still required."
            },
            cancellationToken).ConfigureAwait(false);

        await _repository.AddAsync(engagement, cancellationToken).ConfigureAwait(false);
        return engagement;
    }

    public async Task<Engagement> TransitionAsync(
        string tenantId,
        Guid engagementId,
        EngagementTransitionKind kind,
        ActorContext actor,
        string correlationId,
        string? reason = null,
        IEngagementAuthorization? authorization = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var engagement = await _repository
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementNotFoundException(tenantId, engagementId);

        // Separation of duties: the approver must differ from whoever submitted it. The
        // aggregate is rehydrated without transition history, so the submit actor comes
        // from the append-only audit trail.
        if (kind == EngagementTransitionKind.Approve)
        {
            var history = await _audit
                .ReadAsync(tenantId, engagementId.ToString("D"), cancellationToken)
                .ConfigureAwait(false);
            var submitter = history
                .LastOrDefault(entry =>
                    entry.Action == $"engagement.{EngagementTransitionKind.SubmitForApproval}")
                ?.ActorId;
            if (submitter is not null
                && string.Equals(submitter, actor.Id, StringComparison.Ordinal))
            {
                throw new SelfApprovalException(actor.Id);
            }
        }

        var expectedVersion = engagement.Version;
        var record = engagement.Apply(
            kind,
            actor.Id,
            actor.Category,
            _clock.UtcNow,
            correlationId,
            reason,
            authorization);

        var transitionDetail = $"{record.From} -> {record.To}";
        var auditReason = string.IsNullOrWhiteSpace(record.Reason)
            ? transitionDetail
            : $"{transitionDetail}: {record.Reason}";

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = engagement.TenantId,
                EngagementId = engagement.Id.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = $"engagement.{kind}",
                OccurredAtUtc = record.OccurredAtUtc,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = auditReason
            },
            cancellationToken).ConfigureAwait(false);

        await _repository
            .SaveAsync(engagement, expectedVersion, cancellationToken)
            .ConfigureAwait(false);

        return engagement;
    }

    public Task<Engagement?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.FindAsync(tenantId, engagementId, cancellationToken);

    public Task<IReadOnlyList<Engagement>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        _repository.ListAsync(tenantId, cancellationToken);
}