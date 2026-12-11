using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>Creates and updates the per-engagement action policy with an audit record.</summary>
public sealed class ActionPolicyService
{
    private readonly IActionPolicyRepository _repository;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public ActionPolicyService(
        IActionPolicyRepository repository,
        AuditService audit,
        IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<ActionPolicy> ConfigureAsync(
        string tenantId,
        Guid engagementId,
        IReadOnlyDictionary<ActionClass, ApprovalMode> modes,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(modes);

        var existing = await _repository
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        ActionPolicy policy;
        string action;
        long? expectedRevision = null;

        if (existing is null)
        {
            policy = ActionPolicy.Create(tenantId, engagementId, modes, _clock.UtcNow, actor.Id);
            action = "action.policy.created";
        }
        else
        {
            expectedRevision = existing.Revision;
            policy = existing.Update(modes, _clock.UtcNow, actor.Id);
            action = "action.policy.updated";
        }

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = engagementId.ToString("D"),
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = action,
                OccurredAtUtc = policy.UpdatedAtUtc,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = $"Action policy v{policy.Version}: {Describe(policy)}."
            },
            cancellationToken).ConfigureAwait(false);

        if (expectedRevision is null)
        {
            await _repository.AddAsync(policy, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _repository
                .SaveAsync(policy, expectedRevision.Value, cancellationToken)
                .ConfigureAwait(false);
        }

        return policy;
    }

    public Task<ActionPolicy?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.FindAsync(tenantId, engagementId, cancellationToken);

    private static string Describe(ActionPolicy policy) =>
        string.Join(
            ", ",
            Enum.GetValues<ActionClass>()
                .Order()
                .Select(action => $"{action}={policy.ModeFor(action)}"));
}