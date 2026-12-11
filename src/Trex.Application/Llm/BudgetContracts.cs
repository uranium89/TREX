using Trex.Domain.Llm;

namespace Trex.Application.Llm;

public sealed record BudgetReservation(
    Guid Id,
    string TenantId,
    Guid EngagementId,
    string WorkerId,
    string IntentId,
    long EstimatedTokens,
    DateTimeOffset ReservedAtUtc,
    BudgetUsage EngagementUsage,
    BudgetUsage WorkerUsage);

public sealed record BudgetDecision(
    bool Allowed,
    bool WrapUpRequired,
    string Reason,
    BudgetReservation? Reservation)
{
    public static BudgetDecision Allow(BudgetReservation reservation, bool wrapUp, string reason) =>
        new(true, wrapUp, reason, reservation);

    public static BudgetDecision Deny(string reason) => new(false, false, reason, null);
}

public sealed record BudgetedLlmResponse(
    LlmResponse Response,
    BudgetReservation Reservation,
    bool WrapUpRequired);

public interface IBudgetPolicyRepository
{
    Task<BudgetPolicy?> FindAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task AddAsync(BudgetPolicy policy, CancellationToken cancellationToken = default);

    Task SaveAsync(
        BudgetPolicy policy,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}

public interface IBudgetAccountingStore
{
    Task<BudgetReservation?> TryReserveAsync(
        BudgetPolicy policy,
        string tenantId,
        Guid engagementId,
        string workerId,
        string intentId,
        long estimatedTokens,
        DateTimeOffset reservedAtUtc,
        CancellationToken cancellationToken = default);

    Task ReconcileAsync(
        string tenantId,
        Guid reservationId,
        long actualTokens,
        bool isEstimated,
        DateTimeOffset reconciledAtUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BudgetUsage>> GetUsageAsync(
        string tenantId,
        Guid engagementId,
        string? workerId = null,
        CancellationToken cancellationToken = default);
}

public sealed class LlmBudgetExceededException(BudgetDecision decision)
    : Exception(decision.Reason)
{
    public BudgetDecision Decision { get; } = decision;
}

public sealed class BudgetConcurrencyException(Guid engagementId, Exception innerException)
    : Exception($"Budget accounting for engagement '{engagementId}' was modified concurrently.", innerException)
{
    public Guid EngagementId { get; } = engagementId;
}