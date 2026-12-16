using System.Diagnostics;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Governance;

public sealed class WorkGateTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly ActorContext Human = new("human-1", AuditActorCategory.Human);

    [Fact]
    public async Task Work_is_allowed_inside_the_window()
    {
        var harness = CreateHarness(ApprovedRoe(Now.AddHours(-1), Now.AddHours(2)));

        using var lease = await harness.Gate.AcquireAsync(
            "tenant-a", EngagementId, Guid.NewGuid(), "corr");

        Assert.False(lease.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task Engagement_stop_cancels_active_work_within_five_seconds()
    {
        var harness = CreateHarness(ApprovedRoe(Now.AddHours(-1), Now.AddHours(2)));
        using var lease = await harness.Gate.AcquireAsync(
            "tenant-a", EngagementId, Guid.NewGuid(), "corr");

        var stopwatch = Stopwatch.StartNew();
        await harness.KillSwitch.StopEngagementAsync(
            "tenant-a", EngagementId, Human, "operator stop", "stop-corr");
        await WaitForCancellationAsync(TimeSpan.FromSeconds(5), lease.Token);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Work_is_blocked_when_no_roe_is_current()
    {
        var harness = CreateHarness(roe: null);

        await Assert.ThrowsAsync<WorkBlockedException>(
            () => harness.Gate.AcquireAsync("tenant-a", EngagementId, Guid.NewGuid(), "corr"));
    }

    [Fact]
    public async Task Work_is_blocked_outside_the_window_and_expired_work_is_stopped()
    {
        var harness = CreateHarness(ApprovedRoe(Now.AddHours(-3), Now.AddHours(-2)));

        await Assert.ThrowsAsync<WorkBlockedException>(
            () => harness.Gate.AcquireAsync("tenant-a", EngagementId, Guid.NewGuid(), "corr"));

        var state = await harness.StopRepository.FindAsync(
            "tenant-a", StopScope.Engagement, EngagementId);
        Assert.True(state!.IsStopped);
        Assert.Contains("expired", state.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Future_window_is_blocked_without_stopping()
    {
        var harness = CreateHarness(ApprovedRoe(Now.AddHours(1), Now.AddHours(2)));

        await Assert.ThrowsAsync<WorkBlockedException>(
            () => harness.Gate.AcquireAsync("tenant-a", EngagementId, Guid.NewGuid(), "corr"));

        Assert.Null(await harness.StopRepository.FindAsync(
            "tenant-a", StopScope.Engagement, EngagementId));
    }

    [Fact]
    public async Task Expiry_watchdog_stops_running_work_and_survives_a_restart()
    {
        var harness = CreateHarness(ApprovedRoe(Now.AddMinutes(-1), Now.AddMilliseconds(400)));
        using var lease = await harness.Gate.AcquireAsync(
            "tenant-a", EngagementId, Guid.NewGuid(), "corr");

        var stopwatch = Stopwatch.StartNew();
        await WaitForCancellationAsync(TimeSpan.FromSeconds(5), lease.Token);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));
        var state = await harness.StopRepository.FindAsync(
            "tenant-a", StopScope.Engagement, EngagementId);
        Assert.True(state!.IsStopped);
        Assert.Contains("expired", state.Reason, StringComparison.OrdinalIgnoreCase);

        // Simulate a process restart: the in-memory registry is empty, but durable stop state
        // still blocks a fresh dispatch.
        var restarted = CreateHarness(
            ApprovedRoe(Now.AddMinutes(-1), Now.AddMilliseconds(400)),
            harness.StopRepository);
        await Assert.ThrowsAsync<WorkBlockedException>(
            () => restarted.Gate.AcquireAsync("tenant-a", EngagementId, Guid.NewGuid(), "corr-2"));
    }

    [Fact]
    public async Task Expiry_watchdog_supports_windows_longer_than_the_maximum_task_delay()
    {
        // Task.Delay rejects delays above ~49.7 days; a 50-day RoE window must still
        // acquire work without the watchdog cancelling the lease.
        var harness = CreateHarness(ApprovedRoe(Now.AddDays(-1), Now.AddDays(50)));
        using var lease = await harness.Gate.AcquireAsync(
            "tenant-a", EngagementId, Guid.NewGuid(), "corr");

        await Task.Delay(TimeSpan.FromMilliseconds(500));

        Assert.False(lease.Token.IsCancellationRequested);
        Assert.Null(await harness.StopRepository.FindAsync(
            "tenant-a", StopScope.Engagement, EngagementId));
    }

    [Fact]
    public async Task Global_stop_blocks_all_engagements()
    {
        var harness = CreateHarness(ApprovedRoe(Now.AddHours(-1), Now.AddHours(2)));
        await harness.KillSwitch.StopGlobalAsync(Human, "global incident", "corr");

        await Assert.ThrowsAsync<WorkBlockedException>(
            () => harness.Gate.AcquireAsync("tenant-b", Guid.NewGuid(), Guid.NewGuid(), "corr"));
    }

    [Fact]
    public async Task Stop_during_dispatch_cannot_leave_an_uncancelled_lease()
    {
        var harness = CreateHarness(ApprovedRoe(Now.AddHours(-1), Now.AddHours(2)));
        await harness.KillSwitch.StopEngagementAsync(
            "tenant-a", EngagementId, Human, "pre-stopped", "corr");

        await Assert.ThrowsAsync<WorkBlockedException>(
            () => harness.Gate.AcquireAsync("tenant-a", EngagementId, Guid.NewGuid(), "corr-2"));
    }

    private static Harness CreateHarness(
        RulesOfEngagement? roe,
        FakeStopStateRepository? stopRepository = null)
    {
        var audit = new CapturingAuditLog();
        var auditService = new AuditService(audit, new FixedClock());
        var registry = new InMemoryWorkCancellationRegistry();
        var repository = stopRepository ?? new FakeStopStateRepository();
        var killSwitch = new KillSwitchService(
            repository,
            registry,
            auditService,
            new FixedClock());
        var gate = new WorkGate(
            killSwitch,
            new FakeRoeRepository(roe),
            registry,
            new FixedClock());
        return new Harness(gate, killSwitch, repository, audit);
    }

    private static RulesOfEngagement? ApprovedRoe(DateTimeOffset from, DateTimeOffset until)
    {
        if (until <= from)
        {
            return null;
        }

        var roe = RulesOfEngagement.CreateDraft(
            "tenant-a",
            EngagementId,
            1,
            null,
            "Example Customer Security",
            new string('a', 64),
            "signature-id=123",
            from,
            until,
            "UTC",
            [ScopeRule.Create(ScopeListKind.Allow, "app.lab.example")],
            [],
            [ActionClass.Passive, ActionClass.ActiveRead],
            [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "human-1",
            from,
            Guid.NewGuid());
        roe.Approve("reviewer-1", AuditActorCategory.Human, from, "corr-approve");
        return roe;
    }

    private static async Task WaitForCancellationAsync(TimeSpan timeout, CancellationToken token)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = token.Register(() => completion.TrySetResult());
        await completion.Task.WaitAsync(timeout, CancellationToken.None);
    }

    private sealed record Harness(
        WorkGate Gate,
        KillSwitchService KillSwitch,
        FakeStopStateRepository StopRepository,
        CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeRoeRepository(RulesOfEngagement? current) : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId, Guid engagementId, int version, CancellationToken cancellationToken = default) =>
            Task.FromResult(current?.TenantId == tenantId && current.EngagementId == engagementId
                && current.Version == version ? current : null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(current?.TenantId == tenantId && current.EngagementId == engagementId
                ? current : null);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(current?.TenantId == tenantId
                && current.EngagementId == engagementId
                && current.Status == RoeStatus.Approved ? current : null);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>(
                current?.TenantId == tenantId && current.EngagementId == engagementId ? [current] : []);

        public Task AddAsync(RulesOfEngagement roe, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            RulesOfEngagement roe, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeStopStateRepository : IStopStateRepository
    {
        private readonly Dictionary<(string, StopScope, Guid), StopState> _items = [];

        public Task<StopState?> FindAsync(
            string tenantId, StopScope scope, Guid engagementId,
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
            StopState state, long expectedRevision, CancellationToken cancellationToken = default)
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
}