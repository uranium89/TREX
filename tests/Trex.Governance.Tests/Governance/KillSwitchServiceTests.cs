using System.Diagnostics;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class KillSwitchServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly ActorContext Human = new("human-1", AuditActorCategory.Human);

    [Fact]
    public async Task Engagement_stop_is_durable_audited_and_cancels_work_quickly()
    {
        var repository = new FakeStopStateRepository();
        var registry = new InMemoryWorkCancellationRegistry();
        var audit = new CapturingAuditLog();
        var service = CreateService(repository, registry, audit);
        using var lease = registry.Register("tenant-a", EngagementId, Guid.NewGuid());

        var stopwatch = Stopwatch.StartNew();
        var state = await service.StopEngagementAsync(
            "tenant-a", EngagementId, Human, "operator abort", "corr");
        await WaitForCancellationAsync(TimeSpan.FromSeconds(5), lease.Token);
        stopwatch.Stop();

        Assert.True(state.IsStopped);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.NotNull(await repository.FindAsync("tenant-a", StopScope.Engagement, EngagementId));
        var entry = Assert.Single(audit.Entries);
        Assert.Equal("killswitch.stopped", entry.Action);
        Assert.Equal(AuditOutcome.Allowed, entry.Outcome);
    }

    [Fact]
    public async Task Global_stop_cancels_every_engagement()
    {
        var repository = new FakeStopStateRepository();
        var registry = new InMemoryWorkCancellationRegistry();
        var service = CreateService(repository, registry, new CapturingAuditLog());
        using var first = registry.Register("tenant-a", EngagementId, Guid.NewGuid());
        using var second = registry.Register("tenant-b", Guid.NewGuid(), Guid.NewGuid());

        await service.StopGlobalAsync(Human, "platform incident", "corr");

        await WaitForCancellationAsync(TimeSpan.FromSeconds(5), first.Token);
        await WaitForCancellationAsync(TimeSpan.FromSeconds(5), second.Token);
        Assert.NotNull(await repository.FindAsync(
            StopState.GlobalTenantId, StopScope.Global, Guid.Empty));
    }

    [Fact]
    public async Task EnsureNotStopped_blocks_after_global_or_engagement_stop()
    {
        var repository = new FakeStopStateRepository();
        var service = CreateService(repository, new InMemoryWorkCancellationRegistry(), new CapturingAuditLog());

        await service.StopEngagementAsync("tenant-a", EngagementId, Human, "engagement", "c1");
        await Assert.ThrowsAsync<WorkBlockedException>(
            () => service.EnsureNotStoppedAsync("tenant-a", EngagementId));

        await service.StopGlobalAsync(Human, "global", "c2");
        await Assert.ThrowsAsync<WorkBlockedException>(
            () => service.EnsureNotStoppedAsync("tenant-b", Guid.NewGuid()));
    }

    [Fact]
    public async Task Human_clear_allows_work_again()
    {
        var repository = new FakeStopStateRepository();
        var service = CreateService(repository, new InMemoryWorkCancellationRegistry(), new CapturingAuditLog());
        await service.StopEngagementAsync("tenant-a", EngagementId, Human, "stop", "c1");

        await service.ClearEngagementAsync("tenant-a", EngagementId, new ActorContext("human-2", AuditActorCategory.Human), "c2");

        await service.EnsureNotStoppedAsync("tenant-a", EngagementId);
    }

    [Fact]
    public async Task Clearing_a_global_stop_allows_new_work()
    {
        var repository = new FakeStopStateRepository();
        var registry = new InMemoryWorkCancellationRegistry();
        var service = CreateService(repository, registry, new CapturingAuditLog());

        await service.StopGlobalAsync(Human, "global", "c1");
        await service.ClearGlobalAsync(new ActorContext("human-2", AuditActorCategory.Human), "c2");

        using var lease = registry.Register("tenant-a", EngagementId, Guid.NewGuid());
        Assert.False(lease.Token.IsCancellationRequested);
        await service.EnsureNotStoppedAsync("tenant-a", EngagementId);
    }

    [Fact]
    public async Task Non_human_cannot_stop_or_clear()
    {
        var repository = new FakeStopStateRepository();
        var service = CreateService(repository, new InMemoryWorkCancellationRegistry(), new CapturingAuditLog());
        var model = new ActorContext("model-1", AuditActorCategory.Model);

        await Assert.ThrowsAsync<StopAuthorizationException>(
            () => service.StopEngagementAsync("tenant-a", EngagementId, model, "model stop", "c1"));
        await Assert.ThrowsAsync<StopAuthorizationException>(
            () => service.StopGlobalAsync(model, "model stop", "c2"));

        await service.StopEngagementAsync("tenant-a", EngagementId, Human, "stop", "c3");
        await Assert.ThrowsAsync<StopAuthorizationException>(
            () => service.ClearEngagementAsync("tenant-a", EngagementId, model, "c4"));
    }

    [Fact]
    public async Task Repeated_stop_updates_reason_and_revision()
    {
        var repository = new FakeStopStateRepository();
        var service = CreateService(repository, new InMemoryWorkCancellationRegistry(), new CapturingAuditLog());

        var first = await service.StopEngagementAsync("tenant-a", EngagementId, Human, "first", "c1");
        var second = await service.StopEngagementAsync("tenant-a", EngagementId, Human, "second", "c2");

        Assert.Equal(1, first.Revision);
        Assert.Equal(2, second.Revision);
        Assert.Equal("second", second.Reason);
    }

    [Fact]
    public async Task Audit_failure_prevents_the_stop()
    {
        var repository = new FakeStopStateRepository();
        var registry = new InMemoryWorkCancellationRegistry();
        var service = new KillSwitchService(
            repository,
            registry,
            new AuditService(new ThrowingAuditLog(), new FixedClock()),
            new FixedClock());
        using var lease = registry.Register("tenant-a", EngagementId, Guid.NewGuid());

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => service.StopEngagementAsync("tenant-a", EngagementId, Human, "stop", "c1"));

        Assert.False(lease.Token.IsCancellationRequested);
        Assert.Null(await repository.FindAsync("tenant-a", StopScope.Engagement, EngagementId));
    }

    private static KillSwitchService CreateService(
        IStopStateRepository repository,
        IWorkCancellationRegistry registry,
        CapturingAuditLog audit) =>
        new(repository, registry, new AuditService(audit, new FixedClock()), new FixedClock());

    private static async Task WaitForCancellationAsync(TimeSpan timeout, CancellationToken token)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => completion.TrySetResult());
        await completion.Task.WaitAsync(timeout, CancellationToken.None);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeStopStateRepository : IStopStateRepository
    {
        private readonly Dictionary<(string, StopScope, Guid), StopState> _items = [];

        public Task<StopState?> FindAsync(
            string tenantId,
            StopScope scope,
            Guid engagementId,
            CancellationToken cancellationToken = default)
        {
            var key = (tenantId, scope, engagementId);
            return Task.FromResult(_items.TryGetValue(key, out var state) ? Clone(state) : null);
        }

        public Task AddAsync(StopState state, CancellationToken cancellationToken = default)
        {
            _items[(state.TenantId, state.Scope, state.EngagementId)] = Clone(state);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            StopState state,
            long expectedRevision,
            CancellationToken cancellationToken = default)
        {
            var key = (state.TenantId, state.Scope, state.EngagementId);
            if (!_items.TryGetValue(key, out var stored) || stored.Revision != expectedRevision)
            {
                throw new InvalidOperationException("stop state revision mismatch");
            }

            _items[key] = Clone(state);
            return Task.CompletedTask;
        }

        private static StopState Clone(StopState state) => StopState.Rehydrate(
            state.TenantId,
            state.Scope,
            state.EngagementId,
            state.IsStopped,
            state.Reason,
            state.StoppedBy,
            state.StoppedByCategory,
            state.StoppedAtUtc,
            state.ClearedBy,
            state.ClearedAtUtc,
            state.Revision);
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntryDraft> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            Entries.Add(draft);
            return Task.FromResult(AuditEntry.Create(
                draft.TenantId,
                Entries.Count,
                draft.EngagementId,
                draft.ActorId,
                draft.ActorCategory,
                draft.Action,
                draft.OccurredAtUtc,
                draft.CorrelationId,
                draft.Outcome,
                draft.Reason,
                AuditHashChain.GenesisHash));
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }

    private sealed class ThrowingAuditLog : IAuditLog
    {
        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("audit store unavailable");

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}