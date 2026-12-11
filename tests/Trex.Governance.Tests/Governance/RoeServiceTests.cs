using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Governance;

public sealed class RoeServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);

    [Fact]
    public async Task Create_draft_assigns_version_one_and_audits()
    {
        var (service, engagements, roes, audit) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);

        var roe = await service.CreateDraftAsync(
            "tenant-a", engagement.Id, Content(), Actor, "corr-create");

        Assert.Equal(1, roe.Version);
        Assert.Equal(RoeStatus.Draft, roe.Status);
        Assert.Single(await roes.ListAsync("tenant-a", engagement.Id));
        var entry = Assert.Single(audit.Entries);
        Assert.Equal("roe.created", entry.Action);
        Assert.Equal(engagement.Id.ToString("D"), entry.EngagementId);
    }

    [Fact]
    public async Task Second_draft_is_rejected_until_the_first_is_reviewed()
    {
        var (service, engagements, _, _) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);
        await service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr-1");

        await Assert.ThrowsAsync<RoeDraftPendingException>(
            () => service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr-2"));
    }

    [Fact]
    public async Task Approval_makes_the_version_current_and_auditable()
    {
        var (service, engagements, roes, audit) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);
        await service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr-create");
        audit.Entries.Clear();

        var approved = await service.ApproveAsync(
            "tenant-a", engagement.Id, 1, Reviewer, "corr-approve");

        Assert.Equal(RoeStatus.Approved, approved.Status);
        Assert.Equal("reviewer-1", approved.ApprovedBy);
        Assert.Equal("corr-approve", approved.ApprovalCorrelationId);
        var current = await service.FindCurrentApprovedAsync("tenant-a", engagement.Id);
        Assert.Equal(1, current!.Version);
        var entry = Assert.Single(audit.Entries);
        Assert.Equal("roe.approved", entry.Action);
        Assert.Equal("reviewer-1", entry.ActorId);
    }

    [Fact]
    public async Task Amendment_is_a_new_version_and_supersedes_prior_approval()
    {
        var (service, engagements, _, audit) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);
        var version1 = await service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr-1");
        await service.ApproveAsync("tenant-a", engagement.Id, 1, Reviewer, "corr-2");

        var version2 = await service.CreateDraftAsync(
            "tenant-a",
            engagement.Id,
            Content(validFrom: Now.AddDays(1), validUntil: Now.AddDays(2), allow: "new.lab.example"),
            Actor,
            "corr-3");

        Assert.Equal(2, version2.Version);
        Assert.Equal(1, version2.AmendsVersion);
        await service.ApproveAsync("tenant-a", engagement.Id, 2, Reviewer, "corr-4");

        var current = await service.FindCurrentApprovedAsync("tenant-a", engagement.Id);
        Assert.Equal(2, current!.Version);
        var superseded = await service.ListAsync("tenant-a", engagement.Id);
        Assert.Equal(RoeStatus.Superseded, superseded.Single(item => item.Version == 1).Status);
        Assert.Contains(audit.Entries, entry => entry.Action == "roe.superseded");
        Assert.Equal(1, version1.Version);
    }

    [Fact]
    public async Task Authorization_is_returned_only_for_a_current_valid_window()
    {
        var (service, engagements, _, _) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);
        await service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr-1");

        Assert.Null(await service.GetAuthorizationAsync("tenant-a", engagement.Id, Now));

        await service.ApproveAsync("tenant-a", engagement.Id, 1, Reviewer, "corr-2");

        Assert.NotNull(await service.GetAuthorizationAsync("tenant-a", engagement.Id, Now));
        Assert.Null(await service.GetAuthorizationAsync("tenant-a", engagement.Id, Now.AddHours(-3)));
        Assert.Null(await service.GetAuthorizationAsync("tenant-a", engagement.Id, Now.AddHours(4)));
    }

    [Fact]
    public async Task Self_approval_of_an_amendment_does_not_retire_the_current_approval()
    {
        var (service, engagements, _, _) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);
        await service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "c1");
        await service.ApproveAsync("tenant-a", engagement.Id, 1, Reviewer, "c2");
        await service.CreateDraftAsync(
            "tenant-a", engagement.Id, Content(allow: "new.lab.example"), Actor, "c3");

        await Assert.ThrowsAsync<SelfApprovalException>(
            () => service.ApproveAsync("tenant-a", engagement.Id, 2, Actor, "c4"));

        var current = await service.FindCurrentApprovedAsync("tenant-a", engagement.Id);
        Assert.Equal(1, current!.Version);
        Assert.Equal(RoeStatus.Approved, current.Status);
    }

    [Fact]
    public async Task Terminal_engagements_cannot_receive_new_authorization()
    {
        var (service, engagements, _, _) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Completed);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr"));
    }

    [Fact]
    public async Task Unknown_engagement_is_not_found()
    {
        var (service, _, _, _) = CreateService();

        await Assert.ThrowsAsync<EngagementNotFoundException>(
            () => service.CreateDraftAsync("tenant-a", Guid.NewGuid(), Content(), Actor, "corr"));
    }

    [Fact]
    public async Task Missing_version_cannot_be_approved()
    {
        var (service, engagements, _, _) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);

        await Assert.ThrowsAsync<RoeNotFoundException>(
            () => service.ApproveAsync("tenant-a", engagement.Id, 7, Reviewer, "corr"));
    }

    [Fact]
    public async Task Audit_failure_blocks_draft_creation()
    {
        var (service, engagements, roes, _) = CreateService(throwingAudit: true);
        var engagement = await engagements.AddAsync(EngagementState.Draft);

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr"));

        Assert.Empty(await roes.ListAsync("tenant-a", engagement.Id));
    }

    [Fact]
    public async Task Audit_failure_blocks_approval()
    {
        var (service, engagements, roes, _) = CreateService();
        var engagement = await engagements.AddAsync(EngagementState.Draft);
        await service.CreateDraftAsync("tenant-a", engagement.Id, Content(), Actor, "corr-1");

        var failing = CreateService(engagements, roes, throwingAudit: true).Service;

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => failing.ApproveAsync("tenant-a", engagement.Id, 1, Reviewer, "corr-2"));

        var stored = (await roes.ListAsync("tenant-a", engagement.Id)).Single();
        Assert.Equal(RoeStatus.Draft, stored.Status);
    }

    private static (RoeService Service, InMemoryEngagementRepository Engagements, InMemoryRoeRepository Roes, CapturingAuditLog Audit)
        CreateService(bool throwingAudit = false)
    {
        var engagements = new InMemoryEngagementRepository();
        var roes = new InMemoryRoeRepository();
        return CreateService(engagements, roes, throwingAudit);
    }

    private static (RoeService Service, InMemoryEngagementRepository Engagements, InMemoryRoeRepository Roes, CapturingAuditLog Audit)
        CreateService(
            InMemoryEngagementRepository engagements,
            InMemoryRoeRepository roes,
            bool throwingAudit = false)
    {
        var audit = new CapturingAuditLog();
        IAuditLog log = throwingAudit ? new ThrowingAuditLog() : audit;
        var service = new RoeService(
            roes,
            engagements,
            new AuditService(log, new FixedClock()),
            new FixedClock());
        return (service, engagements, roes, audit);
    }

    private static RoeContent Content(
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validUntil = null,
        string allow = "app.lab.example") => new()
        {
            AuthorizingParty = "Example Customer Security",
            DocumentHash = new string('a', 64),
            SignatureMetadata = "signature-id=123",
            ValidFromUtc = validFrom ?? Now.AddHours(-1),
            ValidUntilUtc = validUntil ?? Now.AddHours(2),
            TimeZoneId = "UTC",
            AllowRules = [ScopeRule.Create(ScopeListKind.Allow, allow)],
            DenyRules = [ScopeRule.Create(ScopeListKind.Deny, "admin.lab.example")],
            PermittedActionClasses = [ActionClass.Passive, ActionClass.ActiveRead],
            RateLimits = [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))]
        };

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class InMemoryEngagementRepository : IEngagementRepository
    {
        private readonly Dictionary<(string TenantId, Guid Id), Engagement> _items = [];

        public Task<Engagement?> FindAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue((tenantId, engagementId), out var engagement)
                ? CloneEngagement(engagement)
                : null);

        public Task<IReadOnlyList<Engagement>> ListAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Engagement>>(
                _items.Where(item => item.Key.TenantId == tenantId)
                    .Select(item => CloneEngagement(item.Value))
                    .ToArray());

        public Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default)
        {
            _items[(engagement.TenantId, engagement.Id)] = CloneEngagement(engagement);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            Engagement engagement,
            long expectedVersion,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("RoeService tests do not mutate engagements.");

        public Task<Engagement> AddAsync(EngagementState state)
        {
            var engagement = Engagement.Rehydrate(
                "tenant-a",
                Guid.NewGuid(),
                "lab",
                state,
                Now,
                Now,
                "human-1",
                0);
            _items[(engagement.TenantId, engagement.Id)] = engagement;
            return Task.FromResult(CloneEngagement(engagement));
        }

        private static Engagement CloneEngagement(Engagement engagement) => Engagement.Rehydrate(
            engagement.TenantId,
            engagement.Id,
            engagement.Name,
            engagement.State,
            engagement.CreatedAtUtc,
            engagement.UpdatedAtUtc,
            engagement.CreatedBy,
            engagement.Version);
    }

    private sealed class InMemoryRoeRepository : IRoeRepository
    {
        private readonly Dictionary<(string TenantId, Guid EngagementId, int Version), RulesOfEngagement> _items = [];

        public Task<RulesOfEngagement?> FindAsync(
            string tenantId,
            Guid engagementId,
            int version,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue((tenantId, engagementId, version), out var roe)
                ? Clone(roe)
                : null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Values
                .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
                .OrderByDescending(item => item.Version)
                .Select(Clone)
                .FirstOrDefault());

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Values
                .Where(item => item.TenantId == tenantId
                    && item.EngagementId == engagementId
                    && item.Status == RoeStatus.Approved)
                .OrderByDescending(item => item.Version)
                .Select(Clone)
                .FirstOrDefault());

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>(
                _items.Values
                    .Where(item => item.TenantId == tenantId && item.EngagementId == engagementId)
                    .OrderByDescending(item => item.Version)
                    .Select(Clone)
                    .ToArray());

        public Task AddAsync(RulesOfEngagement roe, CancellationToken cancellationToken = default)
        {
            _items[(roe.TenantId, roe.EngagementId, roe.Version)] = Clone(roe);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            RulesOfEngagement roe,
            long expectedRevision,
            CancellationToken cancellationToken = default)
        {
            var key = (roe.TenantId, roe.EngagementId, roe.Version);
            if (!_items.TryGetValue(key, out var stored))
            {
                throw new RoeNotFoundException(roe.TenantId, roe.EngagementId, roe.Version);
            }

            if (stored.Revision != expectedRevision)
            {
                throw new RoeConcurrencyException(
                    roe.EngagementId,
                    roe.Version,
                    new InvalidOperationException("revision mismatch"));
            }

            _items[key] = Clone(roe);
            return Task.CompletedTask;
        }

        private static RulesOfEngagement Clone(RulesOfEngagement roe) => RulesOfEngagement.Rehydrate(
            roe.TenantId,
            roe.Id,
            roe.EngagementId,
            roe.Version,
            roe.AmendsVersion,
            roe.Status,
            roe.AuthorizingParty,
            roe.DocumentHash,
            roe.SignatureMetadata,
            roe.ValidFromUtc,
            roe.ValidUntilUtc,
            roe.TimeZoneId,
            roe.AllowRules,
            roe.DenyRules,
            roe.PermittedActionClasses,
            roe.RateLimits,
            roe.CreatedBy,
            roe.CreatedAtUtc,
            roe.ApprovedBy,
            roe.ApprovedAtUtc,
            roe.ApprovalCorrelationId,
            roe.Revision);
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
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);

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