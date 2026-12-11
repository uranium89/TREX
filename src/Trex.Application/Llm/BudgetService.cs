using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Llm;

namespace Trex.Application.Llm;

/// <summary>
/// Configures and reserves token/turn budgets. Reservation is atomic across engagement and
/// worker rows; a denied reservation means no model call may run. Budgets never authorize.
/// </summary>
public sealed class BudgetService
{
    private readonly IBudgetPolicyRepository _policyRepository;
    private readonly IBudgetAccountingStore _accounting;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public BudgetService(
        IBudgetPolicyRepository policyRepository,
        IBudgetAccountingStore accounting,
        AuditService audit,
        IClock clock)
    {
        _policyRepository = policyRepository ?? throw new ArgumentNullException(nameof(policyRepository));
        _accounting = accounting ?? throw new ArgumentNullException(nameof(accounting));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<BudgetPolicy> ConfigureAsync(
        string tenantId,
        Guid engagementId,
        long engagementTokenCap,
        long engagementTurnCap,
        long workerTokenCap,
        long workerTurnCap,
        int wrapUpThresholdPercent,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var existing = await _policyRepository
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        BudgetPolicy policy;
        long? expectedRevision = null;
        string action;

        if (existing is null)
        {
            policy = BudgetPolicy.Create(
                tenantId,
                engagementId,
                engagementTokenCap,
                engagementTurnCap,
                workerTokenCap,
                workerTurnCap,
                wrapUpThresholdPercent,
                _clock.UtcNow,
                actor.Id);
            action = "llm.budget.configured";
        }
        else
        {
            expectedRevision = existing.Revision;
            policy = existing.Update(
                engagementTokenCap,
                engagementTurnCap,
                workerTokenCap,
                workerTurnCap,
                wrapUpThresholdPercent,
                _clock.UtcNow,
                actor.Id);
            action = "llm.budget.updated";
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
                Reason = $"Budget policy v{policy.Revision}: engagement {policy.EngagementTokenCap} tokens/"
                    + $"{policy.EngagementTurnCap} turns; worker {policy.WorkerTokenCap} tokens/"
                    + $"{policy.WorkerTurnCap} turns; wrap-up at {policy.WrapUpThresholdPercent}%."
            },
            cancellationToken).ConfigureAwait(false);

        if (expectedRevision is null)
        {
            await _policyRepository.AddAsync(policy, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _policyRepository
                .SaveAsync(policy, expectedRevision.Value, cancellationToken)
                .ConfigureAwait(false);
        }

        return policy;
    }

    public async Task<BudgetDecision> ReserveAsync(
        string tenantId,
        Guid engagementId,
        string workerId,
        string intentId,
        long estimatedTokens,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(estimatedTokens, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(workerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(intentId);

        var policy = await _policyRepository
            .FindAsync(tenantId, engagementId, cancellationToken)
            .ConfigureAwait(false);

        if (policy is null)
        {
            return BudgetDecision.Deny("No LLM budget policy is configured for this engagement.");
        }

        var reservation = await _accounting
            .TryReserveAsync(
                policy,
                tenantId,
                engagementId,
                workerId,
                intentId,
                estimatedTokens,
                _clock.UtcNow,
                cancellationToken)
            .ConfigureAwait(false);

        if (reservation is null)
        {
            return BudgetDecision.Deny(
                "The engagement or worker token/turn budget is exhausted; no new model work may start.");
        }

        var wrapUp = IsNearCap(reservation, policy);
        return BudgetDecision.Allow(
            reservation,
            wrapUp,
            wrapUp
                ? "Budget is near its cap; produce a bounded wrap-up and stop new work."
                : "Budget reserved.");
    }

    public Task ReconcileAsync(
        string tenantId,
        Guid reservationId,
        long actualTokens,
        bool isEstimated,
        CancellationToken cancellationToken = default) =>
        _accounting.ReconcileAsync(
            tenantId,
            reservationId,
            actualTokens,
            isEstimated,
            _clock.UtcNow,
            cancellationToken);

    public Task<IReadOnlyList<BudgetUsage>> GetUsageAsync(
        string tenantId,
        Guid engagementId,
        string? workerId = null,
        CancellationToken cancellationToken = default) =>
        _accounting.GetUsageAsync(tenantId, engagementId, workerId, cancellationToken);

    private static bool IsNearCap(BudgetReservation reservation, BudgetPolicy policy)
    {
        var percent = policy.WrapUpThresholdPercent / 100d;

        static bool Near(double remaining, double cap, double threshold) =>
            cap > 0 && remaining / cap <= threshold;

        return Near(reservation.EngagementUsage.TokensRemaining, reservation.EngagementUsage.TokenCap, percent)
            || Near(reservation.EngagementUsage.TurnsRemaining, reservation.EngagementUsage.TurnCap, percent)
            || Near(reservation.WorkerUsage.TokensRemaining, reservation.WorkerUsage.TokenCap, percent)
            || Near(reservation.WorkerUsage.TurnsRemaining, reservation.WorkerUsage.TurnCap, percent);
    }
}