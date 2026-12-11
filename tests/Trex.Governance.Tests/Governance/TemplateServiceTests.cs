using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;

namespace Trex.Governance.Tests.Governance;

public sealed class TemplateServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);

    [Fact]
    public async Task Create_and_update_version_the_template_and_audit()
    {
        var harness = CreateHarness();

        var created = await harness.Service.CreateAsync(
            "tenant-a", "Web baseline", Modes(), Budget(), Rates(), ["http"], Actor, "c1");
        var updated = await harness.Service.UpdateAsync(
            "tenant-a", created.Id, "Web baseline v2", Modes(), null, [], ["http", "tls"], Actor, "c2");

        Assert.Equal(1, created.Version);
        Assert.Equal(2, updated.Version);
        Assert.Equal(2, harness.Audit.Entries.Count);
        Assert.Equal("engagement.template.created", harness.Audit.Entries[0].Action);
        Assert.Equal("engagement.template.updated", harness.Audit.Entries[1].Action);
        Assert.Single(await harness.Service.ListAsync("tenant-a"));
    }

    [Fact]
    public async Task Starting_from_a_template_creates_a_draft_and_still_requires_an_approved_roe()
    {
        var harness = CreateHarness();
        var template = await harness.Service.CreateAsync(
            "tenant-a", "Web baseline", Modes(), Budget(), Rates(), ["http"], Actor, "c1");

        var engagement = await harness.Service.StartEngagementAsync(
            "tenant-a", template.Id, "Customer web app", Actor, "c2");

        Assert.Equal(EngagementState.Draft, engagement.State);
        Assert.Equal(template.Id, engagement.TemplateId);
        Assert.Equal(1, engagement.TemplateVersion);
        Assert.Equal(0, harness.RoeRepository.Items);
        Assert.NotNull(await harness.PolicyRepository.FindAsync("tenant-a", engagement.Id));
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "engagement.template.applied");

        engagement.Apply(
            EngagementTransitionKind.SubmitForApproval,
            Actor.Id,
            Actor.Category,
            Now,
            "submit");
        engagement.Apply(
            EngagementTransitionKind.Approve,
            Actor.Id,
            Actor.Category,
            Now,
            "approve");

        Assert.Throws<AuthorizationMissingException>(
            () => engagement.Apply(
                EngagementTransitionKind.Start,
                Actor.Id,
                Actor.Category,
                Now,
                "start"));
    }

    [Fact]
    public async Task Unknown_template_is_not_found()
    {
        var harness = CreateHarness();

        await Assert.ThrowsAsync<EngagementTemplateNotFoundException>(
            () => harness.Service.StartEngagementAsync(
                "tenant-a", Guid.NewGuid(), "name", Actor, "c"));
    }

    [Fact]
    public async Task Current_template_version_seeds_the_engagement_reference()
    {
        var harness = CreateHarness();
        var created = await harness.Service.CreateAsync(
            "tenant-a", "Web baseline", Modes(), null, [], ["http"], Actor, "c1");
        var updated = await harness.Service.UpdateAsync(
            "tenant-a", created.Id, "Web baseline v2", Modes(), null, [], ["http"], Actor, "c2");

        var engagement = await harness.Service.StartEngagementAsync(
            "tenant-a", created.Id, "Customer web app", Actor, "c3");

        Assert.Equal(updated.Version, engagement.TemplateVersion);
    }

    [Fact]
    public async Task Audit_failure_blocks_template_creation()
    {
        var harness = CreateHarness(throwingAudit: true);

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => harness.Service.CreateAsync(
                "tenant-a", "Web baseline", Modes(), null, [], ["http"], Actor, "c1"));

        Assert.Empty(await harness.Service.ListAsync("tenant-a"));
    }

    private static Harness CreateHarness(bool throwingAudit = false)
    {
        var audit = new CapturingAuditLog();
        IAuditLog log = throwingAudit ? new ThrowingAuditLog() : audit;
        var auditService = new AuditService(log, new FixedClock());
        var engagementRepository = new FakeEngagementRepository();
        var policyRepository = new FakeActionPolicyRepository();
        var roeRepository = new FakeRoeRepository();
        var templateRepository = new FakeTemplateRepository();
        var engagementService = new EngagementService(
            engagementRepository,
            auditService,
            new FixedClock());
        var policyService = new ActionPolicyService(
            policyRepository,
            auditService,
            new FixedClock());
        var service = new TemplateService(
            templateRepository,
            engagementService,
            policyService,
            auditService,
            new FixedClock());
        return new Harness(service, policyRepository, roeRepository, audit);
    }

    private static Dictionary<ActionClass, ApprovalMode> Modes() => new()
    {
        [ActionClass.Passive] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
        [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
        [ActionClass.Destructive] = ApprovalMode.RequireApproval
    };

    private static TemplateBudget Budget() => TemplateBudget.Create(100, 50000, TimeSpan.FromHours(2));

    private static RateLimit[] Rates() => [RateLimit.Create("requests", 30, TimeSpan.FromMinutes(1))];

    private sealed record Harness(
        TemplateService Service,
        FakeActionPolicyRepository PolicyRepository,
        FakeRoeRepository RoeRepository,
        CapturingAuditLog Audit);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeTemplateRepository : IEngagementTemplateRepository
    {
        private readonly Dictionary<(string, Guid), EngagementTemplate> _items = [];

        public Task<EngagementTemplate?> FindAsync(
            string tenantId, Guid templateId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue((tenantId, templateId), out var value) ? Clone(value) : null);

        public Task<IReadOnlyList<EngagementTemplate>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EngagementTemplate>>(
                _items.Where(item => item.Key.Item1 == tenantId).Select(item => Clone(item.Value)).ToArray());

        public Task AddAsync(EngagementTemplate engagementTemplate, CancellationToken cancellationToken = default)
        {
            _items[(engagementTemplate.TenantId, engagementTemplate.Id)] = Clone(engagementTemplate);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            EngagementTemplate engagementTemplate, long expectedRevision,
            CancellationToken cancellationToken = default)
        {
            var key = (engagementTemplate.TenantId, engagementTemplate.Id);
            if (!_items.TryGetValue(key, out var stored) || stored.Revision != expectedRevision)
            {
                throw new EngagementTemplateConcurrencyException(
                    engagementTemplate.Id,
                    new InvalidOperationException("revision mismatch"));
            }

            _items[key] = Clone(engagementTemplate);
            return Task.CompletedTask;
        }

        private static EngagementTemplate Clone(EngagementTemplate value) => EngagementTemplate.Rehydrate(
            value.TenantId,
            value.Id,
            value.Name,
            value.Version,
            value.Revision,
            value.ActionPolicyDefaults,
            value.Budget,
            value.RateLimits,
            value.ToolProfiles,
            value.CreatedBy,
            value.CreatedAtUtc,
            value.UpdatedBy,
            value.UpdatedAtUtc);
    }

    private sealed class FakeEngagementRepository : IEngagementRepository
    {
        private readonly Dictionary<(string, Guid), Engagement> _items = [];

        public Task<Engagement?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue((tenantId, engagementId), out var value) ? Clone(value) : null);

        public Task<IReadOnlyList<Engagement>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Engagement>>([]);

        public Task AddAsync(Engagement engagement, CancellationToken cancellationToken = default)
        {
            _items[(engagement.TenantId, engagement.Id)] = Clone(engagement);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            Engagement engagement, long expectedVersion, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        private static Engagement Clone(Engagement engagement) => Engagement.Rehydrate(
            engagement.TenantId,
            engagement.Id,
            engagement.Name,
            engagement.State,
            engagement.CreatedAtUtc,
            engagement.UpdatedAtUtc,
            engagement.CreatedBy,
            engagement.Version,
            engagement.TemplateId,
            engagement.TemplateVersion);
    }

    private sealed class FakeActionPolicyRepository : IActionPolicyRepository
    {
        private readonly Dictionary<(string, Guid), ActionPolicy> _items = [];

        public Task<ActionPolicy?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue((tenantId, engagementId), out var value) ? value : null);

        public Task AddAsync(ActionPolicy policy, CancellationToken cancellationToken = default)
        {
            _items[(policy.TenantId, policy.EngagementId)] = policy;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            ActionPolicy policy, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeRoeRepository : IRoeRepository
    {
        public int Items { get; private set; }

        public Task<RulesOfEngagement?> FindAsync(
            string tenantId, Guid engagementId, int version, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(null);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(null);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>([]);

        public Task AddAsync(RulesOfEngagement roe, CancellationToken cancellationToken = default)
        {
            Items++;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            RulesOfEngagement roe, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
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