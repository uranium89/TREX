using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Application.Governance;

/// <summary>
/// Durable stop controls. Manual stops require a human actor; RoE expiry uses the system
/// actor. Stop state is persisted before the in-process cancellation fan-out so a restart
/// still blocks new work.
/// </summary>
public sealed class KillSwitchService
{
    private const string SystemActorId = "system:roe-expiry";

    private readonly IStopStateRepository _repository;
    private readonly IWorkCancellationRegistry _registry;
    private readonly AuditService _audit;
    private readonly IClock _clock;

    public KillSwitchService(
        IStopStateRepository repository,
        IWorkCancellationRegistry registry,
        AuditService audit,
        IClock clock)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<StopState> StopGlobalAsync(
        ActorContext actor,
        string reason,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsureHuman(actor, "stop all work");

        return await StopInternalAsync(
            StopState.GlobalTenantId,
            StopScope.Global,
            Guid.Empty,
            actor,
            reason,
            correlationId,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<StopState> StopEngagementAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string reason,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsureHuman(actor, "stop an engagement");

        return await StopInternalAsync(
            tenantId,
            StopScope.Engagement,
            engagementId,
            actor,
            reason,
            correlationId,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<StopState> StopEngagementBySystemAsync(
        string tenantId,
        Guid engagementId,
        string reason,
        string correlationId,
        CancellationToken cancellationToken = default) =>
        StopInternalAsync(
            tenantId,
            StopScope.Engagement,
            engagementId,
            new ActorContext(SystemActorId, AuditActorCategory.System),
            reason,
            correlationId,
            cancellationToken);

    public async Task ClearGlobalAsync(
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsureHuman(actor, "clear the global stop");

        await ClearInternalAsync(
            StopState.GlobalTenantId,
            StopScope.Global,
            Guid.Empty,
            actor,
            correlationId,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearEngagementAsync(
        string tenantId,
        Guid engagementId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsureHuman(actor, "clear an engagement stop");

        await ClearInternalAsync(
            tenantId,
            StopScope.Engagement,
            engagementId,
            actor,
            correlationId,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task EnsureNotStoppedAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        var global = await _repository
            .FindAsync(StopState.GlobalTenantId, StopScope.Global, Guid.Empty, cancellationToken)
            .ConfigureAwait(false);

        if (global?.IsStopped == true)
        {
            throw new WorkBlockedException($"A global stop is active: {global.Reason}");
        }

        var engagement = await _repository
            .FindAsync(tenantId, StopScope.Engagement, engagementId, cancellationToken)
            .ConfigureAwait(false);

        if (engagement?.IsStopped == true)
        {
            throw new WorkBlockedException($"The engagement is stopped: {engagement.Reason}");
        }
    }

    public async Task<bool> IsStoppedAsync(
        string tenantId,
        Guid engagementId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await EnsureNotStoppedAsync(tenantId, engagementId, cancellationToken).ConfigureAwait(false);
            return false;
        }
        catch (WorkBlockedException)
        {
            return true;
        }
    }

    public Task<StopState?> GetStateAsync(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        CancellationToken cancellationToken = default) =>
        _repository.FindAsync(tenantId, scope, engagementId, cancellationToken);

    private async Task<StopState> StopInternalAsync(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        ActorContext actor,
        string reason,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var existing = await _repository
            .FindAsync(tenantId, scope, engagementId, cancellationToken)
            .ConfigureAwait(false);

        var expectedRevision = existing?.Revision;
        StopState state;
        if (existing is null)
        {
            state = StopState.Create(
                tenantId,
                scope,
                engagementId,
                actor.Id,
                actor.Category,
                reason,
                _clock.UtcNow);
        }
        else
        {
            state = existing;
            state.Stop(actor.Id, actor.Category, reason, _clock.UtcNow);
        }

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = scope == StopScope.Engagement ? engagementId.ToString("D") : null,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "killswitch.stopped",
                OccurredAtUtc = state.StoppedAtUtc ?? _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = scope == StopScope.Global
                    ? $"Global stop: {reason}"
                    : $"Engagement {engagementId} stop: {reason}"
            },
            cancellationToken).ConfigureAwait(false);

        try
        {
            if (expectedRevision is null)
            {
                await _repository.AddAsync(state, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _repository
                    .SaveAsync(state, expectedRevision.Value, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            if (scope == StopScope.Global)
            {
                _registry.CancelAll();
            }
            else
            {
                _registry.CancelEngagement(tenantId, engagementId);
            }
        }

        return state;
    }

    private async Task ClearInternalAsync(
        string tenantId,
        StopScope scope,
        Guid engagementId,
        ActorContext actor,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var state = await _repository
            .FindAsync(tenantId, scope, engagementId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new InvalidOperationException("The stop state does not exist.");

        var expectedRevision = state.Revision;
        state.Clear(actor.Id, actor.Category, _clock.UtcNow);

        await _audit.AppendAsync(
            new AuditEntryDraft
            {
                TenantId = tenantId,
                EngagementId = scope == StopScope.Engagement ? engagementId.ToString("D") : null,
                ActorId = actor.Id,
                ActorCategory = actor.Category,
                Action = "killswitch.cleared",
                OccurredAtUtc = state.ClearedAtUtc ?? _clock.UtcNow,
                CorrelationId = correlationId,
                Outcome = AuditOutcome.Allowed,
                Reason = scope == StopScope.Global
                    ? "Global stop cleared."
                    : $"Engagement {engagementId} stop cleared."
            },
            cancellationToken).ConfigureAwait(false);

        await _repository
            .SaveAsync(state, expectedRevision, cancellationToken)
            .ConfigureAwait(false);

        if (scope == StopScope.Global)
        {
            _registry.ClearAll();
        }
    }

    private static void EnsureHuman(ActorContext actor, string operation)
    {
        if (actor.Category != AuditActorCategory.Human)
        {
            throw new StopAuthorizationException($"Only a human may {operation}.");
        }
    }
}