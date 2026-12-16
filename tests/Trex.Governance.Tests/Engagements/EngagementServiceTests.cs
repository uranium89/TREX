using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;

namespace Trex.Governance.Tests.Engagements;

public sealed class EngagementServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);

    [Fact]
    public async Task Create_persists_and_audits_the_draft()
    {
        var repository = new InMemoryRepository();
        var audit = new CapturingAuditLog();
        var service = Service(repository, audit);

        var engagement = await service.CreateAsync("tenant-a", "lab", Actor, "corr-create");

        Assert.Equal(EngagementState.Draft, engagement.State);
        Assert.NotNull(await repository.FindAsync("tenant-a", engagement.Id));
        var entry = Assert.Single(audit.Entries);
        Assert.Equal("engagement.created", entry.Action);
        Assert.Equal(engagement.Id.ToString("D"), entry.EngagementId);
        Assert.Equal("human-1", entry.ActorId);
    }

    [Fact]
    public async Task Transition_writes_an_audit_record_before_saving()
    {
        var repository = new InMemoryRepository();
        var audit = new CapturingAuditLog();
        var service = Service(repository, audit);
        var engagement = await service.CreateAsync("tenant-a", "lab", Actor, "corr-create");
        audit.Entries.Clear();

        var updated = await service.TransitionAsync(
            "tenant-a",
            engagement.Id,
            EngagementTransitionKind.SubmitForApproval,
            Actor,
            "corr-submit",
            reason: "ready for review");

        Assert.Equal(EngagementState.PendingApproval, updated.State);
        Assert.Equal(1, repository.SaveCalls);
        var entry = Assert.Single(audit.Entries);
        Assert.Equal("engagement.SubmitForApproval", entry.Action);
        Assert.Equal("corr-submit", entry.CorrelationId);
        Assert.Equal("Draft -> PendingApproval: ready for review", entry.Reason);
        Assert.Equal(AuditOutcome.Allowed, entry.Outcome);
    }

    [Fact]
    public async Task Approver_must_differ_from_the_submitter()
    {
        var repository = new InMemoryRepository();
        var service = Service(repository, new CapturingAuditLog());
        var engagement = await service.CreateAsync("tenant-a", "lab", Actor, "corr-create");
        await service.TransitionAsync(
            "tenant-a",
            engagement.Id,
            EngagementTransitionKind.SubmitForApproval,
            Actor,
            "corr-submit");

        await Assert.ThrowsAsync<Trex.Domain.Governance.SelfApprovalException>(() =>
            service.TransitionAsync(
                "tenant-a",
                engagement.Id,
                EngagementTransitionKind.Approve,
                Actor,
                "corr-approve"));

        var reviewer = new ActorContext("reviewer-1", AuditActorCategory.Human);
        var approved = await service.TransitionAsync(
            "tenant-a",
            engagement.Id,
            EngagementTransitionKind.Approve,
            reviewer,
            "corr-approve-2");

        Assert.Equal(EngagementState.Approved, approved.State);
    }

    [Fact]
    public async Task Audit_failure_blocks_creation()
    {
        var repository = new InMemoryRepository();
        var service = Service(repository, new ThrowingAuditLog());

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => service.CreateAsync("tenant-a", "lab", Actor, "corr-create"));

        Assert.Equal(0, repository.AddCalls);
        Assert.Empty(repository.Items);
    }

    [Fact]
    public async Task Audit_failure_blocks_the_transition_and_save()
    {
        var repository = new InMemoryRepository();
        var service = Service(repository, new CapturingAuditLog());
        var engagement = await service.CreateAsync("tenant-a", "lab", Actor, "corr-create");

        var failingService = Service(repository, new ThrowingAuditLog());

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => failingService.TransitionAsync(
                "tenant-a",
                engagement.Id,
                EngagementTransitionKind.SubmitForApproval,
                Actor,
                "corr-submit"));

        Assert.Equal(0, repository.SaveCalls);
        var stored = await repository.FindAsync("tenant-a", engagement.Id);
        Assert.Equal(EngagementState.Draft, stored!.State);
    }

    [Fact]
    public async Task Concurrent_write_is_reported_and_not_retried()
    {
        var repository = new InMemoryRepository { FailNextSave = true };
        var service = Service(repository, new CapturingAuditLog());
        var engagement = await service.CreateAsync("tenant-a", "lab", Actor, "corr-create");

        await Assert.ThrowsAsync<EngagementConcurrencyException>(
            () => service.TransitionAsync(
                "tenant-a",
                engagement.Id,
                EngagementTransitionKind.SubmitForApproval,
                Actor,
                "corr-submit"));
    }

    [Fact]
    public async Task Unknown_engagement_is_not_found()
    {
        var service = Service(new InMemoryRepository(), new CapturingAuditLog());

        await Assert.ThrowsAsync<EngagementNotFoundException>(
            () => service.TransitionAsync(
                "tenant-a",
                Guid.NewGuid(),
                EngagementTransitionKind.SubmitForApproval,
                Actor,
                "corr-submit"));
    }

    [Fact]
    public async Task Start_requires_a_current_authorization()
    {
        var repository = new InMemoryRepository();
        var service = Service(repository, new CapturingAuditLog());
        var engagement = await service.CreateAsync("tenant-a", "lab", Actor, "corr-create");
        await service.TransitionAsync(
            "tenant-a", engagement.Id, EngagementTransitionKind.SubmitForApproval, Actor, "c1");
        await service.TransitionAsync(
            "tenant-a",
            engagement.Id,
            EngagementTransitionKind.Approve,
            new ActorContext("reviewer-1", AuditActorCategory.Human),
            "c2");

        await Assert.ThrowsAsync<AuthorizationMissingException>(
            () => service.TransitionAsync(
                "tenant-a", engagement.Id, EngagementTransitionKind.Start, Actor, "c3"));

        var running = await service.TransitionAsync(
            "tenant-a",
            engagement.Id,
            EngagementTransitionKind.Start,
            Actor,
            "c3",
            authorization: new TestAuthorization(Now.AddHours(-1), Now.AddHours(1)));

        Assert.Equal(EngagementState.Running, running.State);
    }

    private static EngagementService Service(IEngagementRepository repository, IAuditLog audit) =>
        new(repository, new AuditService(audit, new FixedClock()), new FixedClock());

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class TestAuthorization(DateTimeOffset from, DateTimeOffset until) : IEngagementAuthorization
    {
        public string AuthorizationReference => "roe-test";

        public bool IsValidAt(DateTimeOffset instant) => instant >= from && instant <= until;
    }

    private sealed class InMemoryRepository : IEngagementRepository
    {
        private readonly Dictionary<(string TenantId, Guid Id), Engagement> _items = [];

        public int AddCalls { get; private set; }

        public int SaveCalls { get; private set; }

        public bool FailNextSave { get; set; }

        public IEnumerable<Engagement> Items => _items.Values;

        public Task<Engagement?> FindAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue((tenantId, engagementId), out var engagement)
                ? Clone(engagement)
                : null);

        public Task<IReadOnlyList<Engagement>> ListAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Engagement>>(
                _items.Where(item => item.Key.TenantId == tenantId).Select(item => item.Value).ToArray());

        public Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default)
        {
            AddCalls++;
            _items[(engagement.TenantId, engagement.Id)] = Clone(engagement);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            Engagement engagement,
            long expectedVersion,
            CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new EngagementConcurrencyException(engagement.Id);
            }

            var stored = _items.GetValueOrDefault((engagement.TenantId, engagement.Id))
                ?? throw new EngagementNotFoundException(engagement.TenantId, engagement.Id);
            if (stored.Version != expectedVersion)
            {
                throw new EngagementConcurrencyException(engagement.Id);
            }

            _items[(engagement.TenantId, engagement.Id)] = Clone(engagement);
            return Task.CompletedTask;
        }

        private static Engagement Clone(Engagement engagement) => Engagement.Rehydrate(
            engagement.TenantId,
            engagement.Id,
            engagement.Name,
            engagement.State,
            engagement.CreatedAtUtc,
            engagement.UpdatedAtUtc,
            engagement.CreatedBy,
            engagement.Version);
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
            string tenantId,
            string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(
                Entries
                    .Where(entry => entry.TenantId == tenantId
                        && (engagementId is null || entry.EngagementId == engagementId))
                    .Select((entry, index) => AuditEntry.Create(
                        entry.TenantId,
                        index + 1,
                        entry.EngagementId,
                        entry.ActorId,
                        entry.ActorCategory,
                        entry.Action,
                        entry.OccurredAtUtc,
                        entry.CorrelationId,
                        entry.Outcome,
                        entry.Reason,
                        AuditHashChain.GenesisHash))
                    .ToArray());

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }

    private sealed class ThrowingAuditLog : IAuditLog
    {
        public Task<AuditEntry> AppendAsync(AuditEntryDraft draft, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("audit store unavailable");

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId,
            string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AuditVerificationResult.Valid(0));
    }
}