using Trex.Application.Tools;
using Trex.Domain.Agent;
using Trex.Domain.Graph;

namespace Trex.Application.Agent;

public sealed record WorkerOptions
{
    public int MaxToolCalls { get; init; } = 5;

    public int MaxAttempts { get; init; } = 3;

    public TimeSpan StaleClaimAfter { get; init; } = TimeSpan.FromMinutes(10);

    public WorkerOptions Validate()
    {
        if (MaxToolCalls is < 1 or > 20)
        {
            throw new InvalidOperationException("MaxToolCalls must be between 1 and 20.");
        }

        if (MaxAttempts is < 1 or > 10)
        {
            throw new InvalidOperationException("MaxAttempts must be between 1 and 10.");
        }

        if (StaleClaimAfter <= TimeSpan.Zero)
        {
            throw new InvalidOperationException("StaleClaimAfter must be positive.");
        }

        return this;
    }
}

public enum WorkerRunStatus
{
    NoWork,
    Completed,
    Failed,
    Cancelled,
    Blocked,
    BudgetExhausted,
    InvalidModelOutput,
    ApprovalRequired
}

public sealed record WorkerRunResult(
    WorkerRunStatus Status,
    string Reason,
    Intent? Intent,
    IReadOnlyList<ExplorationNode> Observations,
    IReadOnlyList<ToolDispatchResult> ToolResults);

public interface IIntentClaimStore
{
    Task<Intent?> ClaimAsync(
        string tenantId,
        Guid engagementId,
        Guid intentId,
        string workerId,
        DateTimeOffset claimedAtUtc,
        CancellationToken cancellationToken = default);

    Task<Intent?> ClaimNextAsync(
        string tenantId,
        Guid engagementId,
        string workerId,
        DateTimeOffset claimedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> RecoverStaleAsync(
        string tenantId,
        Guid engagementId,
        DateTimeOffset claimedBeforeUtc,
        int maxAttempts,
        DateTimeOffset recoveredAtUtc,
        CancellationToken cancellationToken = default);
}