using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Retention;
using Trex.Application.Time;
using Trex.Domain.Audit;

namespace Trex.Infrastructure.Tests.Retention;

public sealed class RetentionServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Actor = new("admin-1", AuditActorCategory.Human);

    [Fact]
    public async Task Expiry_respects_the_boundary_and_is_idempotent()
    {
        var store = new InMemoryRetentionStore();
        store.Evidence.Add(new Item("tenant-a", Guid.NewGuid(), Now.AddDays(-400)));
        store.Evidence.Add(new Item("tenant-a", Guid.NewGuid(), Now.AddDays(-300)));
        var harness = new Harness(store);

        var first = await harness.Service.RunAsync("tenant-a", Actor, "corr");
        var second = await harness.Service.RunAsync("tenant-a", Actor, "corr-2");

        Assert.Equal(1, first.EvidenceDeleted);
        Assert.Equal(0, second.EvidenceDeleted);
        Assert.Single(store.Evidence);
        Assert.Equal(Now.AddDays(-300), store.Evidence[0].CreatedAtUtc);
    }

    [Fact]
    public async Task A_tenant_wide_hold_blocks_all_expiry_until_released()
    {
        var store = new InMemoryRetentionStore();
        store.Evidence.Add(new Item("tenant-a", Guid.NewGuid(), Now.AddYears(-2)));
        var harness = new Harness(store);
        var hold = await harness.Service.PlaceHoldAsync(
            "tenant-a", LegalHoldScope.Tenant, null, "investigation", Actor, "corr");

        var blocked = await harness.Service.RunAsync("tenant-a", Actor, "corr");
        Assert.True(blocked.Skipped);
        Assert.Single(store.Evidence);

        await harness.Service.ReleaseHoldAsync("tenant-a", hold.Id, Actor, "corr-2");
        var run = await harness.Service.RunAsync("tenant-a", Actor, "corr-3");
        Assert.False(run.Skipped);
        Assert.Equal(1, run.EvidenceDeleted);
    }

    [Fact]
    public async Task An_engagement_hold_excludes_only_that_engagement()
    {
        var store = new InMemoryRetentionStore();
        var held = Guid.NewGuid();
        var free = Guid.NewGuid();
        store.Evidence.Add(new Item("tenant-a", held, Now.AddYears(-2)));
        store.Evidence.Add(new Item("tenant-a", free, Now.AddYears(-2)));
        var harness = new Harness(store);
        await harness.Service.PlaceHoldAsync(
            "tenant-a", LegalHoldScope.Engagement, held, "investigation", Actor, "corr");

        var run = await harness.Service.RunAsync("tenant-a", Actor, "corr");

        Assert.Equal(1, run.EvidenceDeleted);
        Assert.Single(store.Evidence);
        Assert.Equal(held, store.Evidence[0].EngagementId);
    }

    [Fact]
    public async Task Policy_changes_are_validated_and_audited()
    {
        var harness = new Harness(new InMemoryRetentionStore());

        await harness.Service.SetPolicyAsync(
            "tenant-a",
            new RetentionPolicy { EvidenceDays = 30, FindingsDays = 60, EngagementsDays = 90 },
            Actor,
            "corr");

        Assert.Equal(30, (await harness.Service.GetPolicyAsync("tenant-a"))!.EvidenceDays);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "retention.policy.changed");
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => harness.Service.SetPolicyAsync(
                "tenant-a", new RetentionPolicy { EvidenceDays = 0 }, Actor, "corr"));
    }

    [Fact]
    public async Task Runs_are_tenant_scoped()
    {
        var store = new InMemoryRetentionStore();
        store.Evidence.Add(new Item("tenant-a", Guid.NewGuid(), Now.AddYears(-2)));
        store.Evidence.Add(new Item("tenant-b", Guid.NewGuid(), Now.AddYears(-2)));
        var harness = new Harness(store);

        var run = await harness.Service.RunAsync("tenant-a", Actor, "corr");

        Assert.Equal(1, run.EvidenceDeleted);
        Assert.Single(store.Evidence);
        Assert.Equal("tenant-b", store.Evidence[0].TenantId);
    }

    private sealed record Item(string TenantId, Guid EngagementId, DateTimeOffset CreatedAtUtc);

    private sealed class Harness
    {
        public Harness(InMemoryRetentionStore store)
        {
            Audit = new CapturingAuditLog();
            var clock = new FixedClock();
            Service = new RetentionService(store, new AuditService(Audit, clock), clock);
        }

        public CapturingAuditLog Audit { get; }

        public RetentionService Service { get; }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class InMemoryRetentionStore : IRetentionStore
    {
        private readonly Dictionary<string, RetentionPolicy> _policies = [];
        private readonly List<LegalHold> _holds = [];

        public List<Item> Evidence { get; } = [];

        public List<Item> Findings { get; } = [];

        public List<Item> Engagements { get; } = [];

        public Task<RetentionPolicy?> FindPolicyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_policies.TryGetValue(tenantId, out var policy) ? policy : null);

        public Task SavePolicyAsync(
            string tenantId, RetentionPolicy policy, DateTimeOffset updatedAtUtc,
            string updatedBy, CancellationToken cancellationToken = default)
        {
            _policies[tenantId] = policy;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<LegalHold>> ListHoldsAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LegalHold>>(
                _holds.Where(hold => hold.TenantId == tenantId).ToArray());

        public Task AddHoldAsync(LegalHold hold, CancellationToken cancellationToken = default)
        {
            _holds.Add(hold);
            return Task.CompletedTask;
        }

        public Task SaveHoldAsync(LegalHold hold, CancellationToken cancellationToken = default)
        {
            var index = _holds.FindIndex(item => item.Id == hold.Id);
            if (index >= 0)
            {
                _holds[index] = hold;
            }

            return Task.CompletedTask;
        }

        public Task<int> DeleteEvidenceAsync(
            string tenantId, DateTimeOffset cutoff,
            IReadOnlySet<Guid> excludedEngagementIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Delete(Evidence, tenantId, cutoff, excludedEngagementIds));

        public Task<int> DeleteFindingsAsync(
            string tenantId, DateTimeOffset cutoff,
            IReadOnlySet<Guid> excludedEngagementIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Delete(Findings, tenantId, cutoff, excludedEngagementIds));

        public Task<int> DeleteEngagementsAsync(
            string tenantId, DateTimeOffset cutoff,
            IReadOnlySet<Guid> excludedEngagementIds,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Delete(Engagements, tenantId, cutoff, excludedEngagementIds));

        private static int Delete(
            List<Item> items,
            string tenantId,
            DateTimeOffset cutoff,
            IReadOnlySet<Guid> excluded)
        {
            var removable = items
                .Where(item => item.TenantId == tenantId
                    && item.CreatedAtUtc < cutoff
                    && !excluded.Contains(item.EngagementId))
                .ToArray();
            foreach (var item in removable)
            {
                items.Remove(item);
            }

            return removable.Length;
        }
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft, CancellationToken cancellationToken = default)
        {
            var entry = AuditEntry.Rehydrate(
                draft.TenantId, Entries.Count + 1, draft.EngagementId, draft.ActorId,
                draft.ActorCategory, draft.Action, draft.OccurredAtUtc, draft.CorrelationId,
                draft.Outcome, draft.Reason, new string('0', 64), new string('1', 64));
            Entries.Add(entry);
            return Task.FromResult(entry);
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId, string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(
                Entries.Where(entry => entry.TenantId == tenantId).ToArray());

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}