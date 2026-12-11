using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>
/// Manages non-authorizing templates and creates Draft engagements from them. A template
/// never creates, copies, or approves a Rules of Engagement, and it cannot carry approval
/// signatures, credentials, or an approved state.
/// </summary>
public sealed class TemplateService
{
    private readonly IEngagementTemplateRepository _repository;
    private readonly EngagementService _engagementService;
    private readonly ActionPolicyService _actionPolicyService;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public TemplateService(
        IEngagementTemplateRepository repository,
        EngagementService engagementService,
        ActionPolicyService actionPolicyService,
        AuditService audit,
        IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _engagementService = engagementService ?? throw new ArgumentNullException(nameof(engagementService));
        _actionPolicyService = actionPolicyService ?? throw new ArgumentNullException(nameof(actionPolicyService));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<EngagementTemplate> CreateAsync(
        string tenantId,
        string name,
        IReadOnlyDictionary<ActionClass, ApprovalMode> actionPolicyDefaults,
        TemplateBudget? budget,
        IEnumerable<RateLimit> rateLimits,
        IEnumerable<string> toolProfiles,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var template = EngagementTemplate.Create(
            tenantId,
            name,
            actionPolicyDefaults,
            budget,
            rateLimits,
            toolProfiles,
            actor.Id,
            _clock.UtcNow);

        await AuditTemplateAsync(
            template,
            actor,
            correlationId,
            "engagement.template.created",
            $"Template v{template.Version} created.",
            cancellationToken).ConfigureAwait(false);
        await _repository.AddAsync(template, cancellationToken).ConfigureAwait(false);
        return template;
    }

    public async Task<EngagementTemplate> UpdateAsync(
        string tenantId,
        Guid templateId,
        string name,
        IReadOnlyDictionary<ActionClass, ApprovalMode> actionPolicyDefaults,
        TemplateBudget? budget,
        IEnumerable<RateLimit> rateLimits,
        IEnumerable<string> toolProfiles,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var existing = await _repository
            .FindAsync(tenantId, templateId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementTemplateNotFoundException(tenantId, templateId);

        var expectedRevision = existing.Revision;
        var updated = existing.Update(
            name,
            actionPolicyDefaults,
            budget,
            rateLimits,
            toolProfiles,
            actor.Id,
            _clock.UtcNow);

        await AuditTemplateAsync(
            updated,
            actor,
            correlationId,
            "engagement.template.updated",
            $"Template v{updated.Version} updated.",
            cancellationToken).ConfigureAwait(false);
        await _repository
            .SaveAsync(updated, expectedRevision, cancellationToken)
            .ConfigureAwait(false);
        return updated;
    }

    public async Task<Engagement> StartEngagementAsync(
        string tenantId,
        Guid templateId,
        string engagementName,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var template = await _repository
            .FindAsync(tenantId, templateId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new EngagementTemplateNotFoundException(tenantId, templateId);

        var engagement = await _engagementService
            .CreateAsync(
                tenantId,
                engagementName,
                actor,
                correlationId,
                template.Id,
                template.Version,
                cancellationToken)
            .ConfigureAwait(false);

        // Apply only non-authorizing defaults. No RoE, scope, approval, or stop state is copied.
        await _actionPolicyService
            .ConfigureAsync(
                tenantId,
                engagement.Id,
                template.ActionPolicyDefaults,
                actor,
                correlationId,
                cancellationToken)
            .ConfigureAwait(false);

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagement.Id.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "engagement.template.applied",
                OccurredAtUtc = _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = $"Engagement seeded from template '{template.Id:D}' v{template.Version}. "
                    + "A newly authored and approved Rules of Engagement is still required."
            },
            cancellationToken).ConfigureAwait(false);

        return engagement;
    }

    public Task<EngagementTemplate?> FindAsync(
        string tenantId,
        Guid templateId,
        CancellationToken cancellationToken = default) =>
        _repository.FindAsync(tenantId, templateId, cancellationToken);

    public Task<IReadOnlyList<EngagementTemplate>> ListAsync(
        string tenantId,
        CancellationToken cancellationToken = default) =>
        _repository.ListAsync(tenantId, cancellationToken);

    private Task<AuditEntry> AuditTemplateAsync(
        EngagementTemplate template,
        ActorContext actor,
        string correlationId,
        string action,
        string reason,
        CancellationToken cancellationToken) =>
        _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = template.TenantId,
                EngagementId = null,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = template.UpdatedAtUtc,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = reason
            },
            cancellationToken);
}