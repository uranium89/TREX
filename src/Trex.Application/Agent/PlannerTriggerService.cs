using System.Collections.Concurrent;

using Trex.Application.Engagements;

namespace Trex.Application.Agent;

public enum PlannerTriggerKind
{
    EngagementStateChanged,
    GraphChanged,
    Manual
}

public sealed record PlannerTrigger(
    string TenantId,
    Guid EngagementId,
    PlannerTriggerKind Kind,
    PlanRequest Request,
    ActorContext Actor,
    string CorrelationId);

/// <summary>In-process event queue for graph/state changes that should wake the planner.</summary>
public sealed class PlannerTriggerBuffer
{
    private readonly ConcurrentQueue<PlannerTrigger> _queue = new();

    public int Count => _queue.Count;

    public void Enqueue(PlannerTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        ArgumentException.ThrowIfNullOrWhiteSpace(trigger.TenantId);
        ArgumentNullException.ThrowIfNull(trigger.Request);
        ArgumentNullException.ThrowIfNull(trigger.Actor);
        _queue.Enqueue(trigger);
    }

    public bool TryDequeue(out PlannerTrigger? trigger) => _queue.TryDequeue(out trigger);

    /// <summary>
    /// Dequeues the first trigger for one engagement, re-queueing unrelated entries. The
    /// buffer is in-process and best-effort; durable plan idempotency covers replays.
    /// </summary>
    public bool TryDequeue(
        string tenantId,
        Guid engagementId,
        out PlannerTrigger? trigger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        trigger = null;
        var count = _queue.Count;
        for (var index = 0; index < count; index++)
        {
            if (!_queue.TryDequeue(out var candidate) || candidate is null)
            {
                continue;
            }

            if (trigger is null
                && string.Equals(candidate.TenantId, tenantId, StringComparison.Ordinal)
                && candidate.EngagementId == engagementId)
            {
                trigger = candidate;
                continue;
            }

            _queue.Enqueue(candidate);
        }

        return trigger is not null;
    }
}

/// <summary>
/// Event-driven planner wake-up. A state/graph change enqueues a trigger; the host loop calls
/// ProcessNextAsync. Plan idempotency prevents duplicate work from repeated events.
/// </summary>
public sealed class PlannerTriggerService
{
    private readonly PlannerService _planner;
    private readonly PlannerTriggerBuffer _queue;

    public PlannerTriggerService(PlannerService planner, PlannerTriggerBuffer queue)
    {
        _planner = planner ?? throw new ArgumentNullException(nameof(planner));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
    }

    public void Enqueue(PlannerTriggerKind kind, string tenantId, Guid engagementId, PlanRequest request, ActorContext actor, string correlationId) =>
        _queue.Enqueue(new PlannerTrigger(tenantId, engagementId, kind, request, actor, correlationId));

    public async Task<PlanResult?> ProcessNextAsync(CancellationToken cancellationToken = default)
    {
        if (!_queue.TryDequeue(out var trigger) || trigger is null)
        {
            return null;
        }

        return await _planner.PlanAsync(
            trigger.TenantId,
            trigger.EngagementId,
            trigger.Request,
            trigger.Actor,
            trigger.CorrelationId,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<PlanResult?> ProcessNextForAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        if (!_queue.TryDequeue(tenantId, engagementId, out var trigger) || trigger is null)
        {
            return null;
        }

        return await _planner.PlanAsync(
            trigger.TenantId,
            trigger.EngagementId,
            trigger.Request,
            trigger.Actor,
            trigger.CorrelationId,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlanResult>> ProcessAllAsync(
        CancellationToken cancellationToken = default)
    {
        var results = new List<PlanResult>();
        while (true)
        {
            var result = await ProcessNextAsync(cancellationToken).ConfigureAwait(false);
            if (result is null)
            {
                return results;
            }

            results.Add(result);
        }
    }
}