using Trex.Domain.Agent;

namespace Trex.Application.Agent;

public enum PlanStatus
{
    Planned,
    NoWork,
    Blocked,
    InvalidModelOutput,
    BudgetExhausted
}

public sealed record PlanRequest(
    string GoalKey,
    string Goal,
    string GraphVersion,
    IReadOnlyList<string> Observations,
    int EstimatedOutputTokens = 512,
    string? Profile = null);

public sealed record PlanResult(
    PlanStatus Status,
    string Reason,
    Plan? Plan,
    IReadOnlyList<Intent> Intents,
    string? Provider);

public interface IPlanRepository
{
    Task<Plan?> FindByKeyAsync(
        string tenantId,
        Guid engagementId,
        string planKey,
        CancellationToken cancellationToken = default);

    Task<Plan> SaveAsync(
        Plan plan,
        IReadOnlyList<Intent> intents,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Intent>> ListIntentsAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default);

    Task<Intent?> FindIntentAsync(
        string tenantId,
        Guid engagementId,
        Guid intentId,
        CancellationToken cancellationToken = default);

    Task SaveIntentAsync(
        Intent intent,
        long expectedRevision,
        CancellationToken cancellationToken = default);
}