using System.Net;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Governance;

public sealed class ActionPolicyEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);

    [Fact]
    public async Task Auto_allowed_class_is_permitted()
    {
        var harness = CreateHarness();

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.get", ActionClass.Passive,
            "app.lab.example", 443, Actor, "corr");

        Assert.Equal(ActionPolicyOutcome.Allow, decision.Outcome);
        Assert.True(decision.IsAllowed);
        Assert.NotNull(decision.ScopeDecision);
        Assert.Equal(AuditOutcome.Allowed, harness.Audit.Entries[^1].Outcome);
    }

    [Fact]
    public async Task Missing_policy_fails_closed()
    {
        var harness = CreateHarness(includePolicy: false);

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.get", ActionClass.Passive,
            "app.lab.example", 443, Actor, "corr");

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
        Assert.Contains("No action policy", decision.Reason, StringComparison.Ordinal);
        Assert.Equal(AuditOutcome.Denied, harness.Audit.Entries[^1].Outcome);
    }

    [Fact]
    public async Task Unknown_action_class_fails_closed()
    {
        var harness = CreateHarness();

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "unknown", (ActionClass)99,
            "app.lab.example", 443, Actor, "corr");

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
        Assert.Contains("Invalid trusted action metadata", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Class_not_permitted_by_roe_is_denied()
    {
        var harness = CreateHarness(permittedActions: [ActionClass.Passive]);

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
            "app.lab.example", 443, Actor, "corr");

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
        Assert.Contains("not permitted", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Out_of_scope_target_is_denied()
    {
        var harness = CreateHarness();

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.get", ActionClass.Passive,
            "other.lab.example", 443, Actor, "corr");

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
        Assert.NotNull(decision.ScopeDecision);
        Assert.False(decision.ScopeDecision.IsAllowed);
        Assert.Contains("scope denied", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Forbidden_class_is_denied()
    {
        var harness = CreateHarness(modes: Modes(activeRead: ApprovalMode.Forbid));

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
            "app.lab.example", 443, Actor, "corr");

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
        Assert.Contains("forbidden", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Approval_required_class_returns_require_approval()
    {
        var harness = CreateHarness(modes: Modes(activeRead: ApprovalMode.RequireApproval));

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
            "app.lab.example", 443, Actor, "corr");

        Assert.Equal(ActionPolicyOutcome.RequireApproval, decision.Outcome);
        Assert.Null(decision.ApprovalId);
        Assert.Equal(AuditOutcome.ApprovalRequired, harness.Audit.Entries[^1].Outcome);
    }

    [Fact]
    public async Task Approved_individual_approval_allows_once()
    {
        var harness = CreateHarness(modes: Modes(activeRead: ApprovalMode.RequireApproval));
        var approval = AddApproved(harness, "http.post", ActionClass.ActiveRead, "app.lab.example", 443);

        var first = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
            "app.lab.example", 443, Actor, "corr-1", approval.Id);
        var second = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
            "app.lab.example", 443, Actor, "corr-2", approval.Id);

        Assert.Equal(ActionPolicyOutcome.Allow, first.Outcome);
        Assert.Equal(approval.Id, first.ApprovalId);
        Assert.Equal(ActionPolicyOutcome.Deny, second.Outcome);
        Assert.Equal(ApprovalStatus.Consumed, (await harness.Approvals.FindAsync("tenant-a", approval.Id))!.Status);
    }

    [Fact]
    public async Task Approval_must_match_action_and_target()
    {
        var harness = CreateHarness(modes: Modes(activeRead: ApprovalMode.RequireApproval));
        var approval = AddApproved(harness, "http.post", ActionClass.ActiveRead, "app.lab.example", 443);

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.put", ActionClass.ActiveRead,
            "app.lab.example", 443, Actor, "corr", approval.Id);

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
        Assert.Contains("does not match", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Destructive_action_requires_individual_approval_even_when_auto_allow()
    {
        var harness = CreateHarness(
            modes: Modes(destructive: ApprovalMode.AutoAllow),
            permittedActions: Enum.GetValues<ActionClass>());

        var withoutApproval = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "db.drop", ActionClass.Destructive,
            "app.lab.example", 443, Actor, "corr-1");
        Assert.Equal(ActionPolicyOutcome.RequireApproval, withoutApproval.Outcome);

        var approval = AddApproved(harness, "db.drop", ActionClass.Destructive, "app.lab.example", 443);
        var allowed = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "db.drop", ActionClass.Destructive,
            "app.lab.example", 443, Actor, "corr-2", approval.Id);

        Assert.Equal(ActionPolicyOutcome.Allow, allowed.Outcome);
    }

    [Fact]
    public async Task Destructive_action_not_permitted_by_roe_is_denied_even_with_approval()
    {
        var harness = CreateHarness(
            modes: Modes(destructive: ApprovalMode.RequireApproval),
            permittedActions: [ActionClass.Passive, ActionClass.ActiveRead]);
        var approval = AddApproved(harness, "db.drop", ActionClass.Destructive, "app.lab.example", 443);

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "db.drop", ActionClass.Destructive,
            "app.lab.example", 443, Actor, "corr", approval.Id);

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
    }

    [Fact]
    public async Task Missing_or_expired_roe_is_denied()
    {
        var missing = CreateHarness(includeRoe: false);
        var missingDecision = await missing.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.get", ActionClass.Passive,
            "app.lab.example", 443, Actor, "corr");
        Assert.Equal(ActionPolicyOutcome.Deny, missingDecision.Outcome);

        var expired = CreateHarness(expiredRoe: true);
        var expiredDecision = await expired.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.get", ActionClass.Passive,
            "app.lab.example", 443, Actor, "corr");
        Assert.Equal(ActionPolicyOutcome.Deny, expiredDecision.Outcome);
        Assert.Contains("not valid", expiredDecision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approval_race_denies_the_loser()
    {
        var harness = CreateHarness(modes: Modes(activeRead: ApprovalMode.RequireApproval));
        var approval = AddApproved(harness, "http.post", ActionClass.ActiveRead, "app.lab.example", 443);
        harness.Approvals.FailNextSave = true;

        var decision = await harness.Evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "http.post", ActionClass.ActiveRead,
            "app.lab.example", 443, Actor, "corr", approval.Id);

        Assert.Equal(ActionPolicyOutcome.Deny, decision.Outcome);
        Assert.Contains("already used", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Audit_failure_fails_closed()
    {
        var harness = CreateHarness(throwingAudit: true);

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => harness.Evaluator.EvaluateAsync(
                "tenant-a", EngagementId, "http.get", ActionClass.Passive,
                "app.lab.example", 443, Actor, "corr"));
    }

    private static Harness CreateHarness(
        Dictionary<ActionClass, ApprovalMode>? modes = null,
        IReadOnlyList<ActionClass>? permittedActions = null,
        bool includePolicy = true,
        bool includeRoe = true,
        bool expiredRoe = false,
        bool throwingAudit = false)
    {
        var audit = new CapturingAuditLog();
        IAuditLog log = throwingAudit ? new ThrowingAuditLog() : audit;
        var auditService = new AuditService(log, new FixedClock());
        var policyRepository = new FakeActionPolicyRepository();
        var approvalRepository = new FakeApprovalRepository();
        var roeRepository = new FakeRoeRepository(
            includeRoe
                ? ApprovedRoe(permittedActions ?? Enum.GetValues<ActionClass>(), expiredRoe)
                : null);
        var resolver = new DelegateResolver(host => host == "app.lab.example"
            ? [IPAddress.Parse("93.184.216.34")]
            : throw new ScopeResolutionException(host, new InvalidOperationException("NXDOMAIN")));
        var scopeEvaluator = new ScopeEvaluator(
            roeRepository,
            resolver,
            auditService,
            new FixedClock(),
            new ScopeEvaluationOptions());

        if (includePolicy)
        {
            policyRepository.AddAsync(ActionPolicy.Create(
                "tenant-a",
                EngagementId,
                modes ?? Modes(),
                Now,
                "human-1")).GetAwaiter().GetResult();
        }

        var evaluator = new ActionPolicyEvaluator(
            policyRepository,
            roeRepository,
            approvalRepository,
            scopeEvaluator,
            auditService,
            new FixedClock());

        return new Harness(evaluator, audit, policyRepository, approvalRepository);
    }

    private static ApprovalRequest AddApproved(
        Harness harness,
        string actionName,
        ActionClass actionClass,
        string host,
        int port)
    {
        var approval = ApprovalRequest.Create(
            "tenant-a",
            EngagementId,
            actionName,
            actionClass,
            host,
            port,
            "human-1",
            "approved test action",
            Now,
            Now.AddMinutes(30));
        approval.Approve(Reviewer.Id, Reviewer.Category, Now, "approved");
        harness.Approvals.AddAsync(approval).GetAwaiter().GetResult();
        return approval;
    }

    private static RulesOfEngagement ApprovedRoe(
        IReadOnlyList<ActionClass> permittedActions,
        bool expired)
    {
        var from = expired ? Now.AddHours(-3) : Now.AddHours(-1);
        var until = expired ? Now.AddHours(-2) : Now.AddHours(2);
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
            permittedActions,
            [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "human-1",
            from,
            Guid.NewGuid());
        roe.Approve("reviewer-1", AuditActorCategory.Human, from, "corr-approve");
        return roe;
    }

    private static Dictionary<ActionClass, ApprovalMode> Modes(
        ApprovalMode activeRead = ApprovalMode.AutoAllow,
        ApprovalMode destructive = ApprovalMode.RequireApproval) => new()
        {
            [ActionClass.Passive] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveRead] = activeRead,
            [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
            [ActionClass.Destructive] = destructive
        };

    private sealed record Harness(
        ActionPolicyEvaluator Evaluator,
        CapturingAuditLog Audit,
        FakeActionPolicyRepository Policies,
        FakeApprovalRepository Approvals);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class DelegateResolver(Func<string, IReadOnlyList<IPAddress>> resolve) : IScopeResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(resolve(host));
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

    private sealed class FakeActionPolicyRepository : IActionPolicyRepository
    {
        private ActionPolicy? _policy;

        public Task<ActionPolicy?> FindAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_policy is not null
                && _policy.TenantId == tenantId
                && _policy.EngagementId == engagementId
                ? _policy
                : null);

        public Task AddAsync(ActionPolicy policy, CancellationToken cancellationToken = default)
        {
            _policy = policy;
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            ActionPolicy policy, long expectedRevision, CancellationToken cancellationToken = default)
        {
            if (_policy?.Revision != expectedRevision)
            {
                throw new ActionPolicyConcurrencyException(
                    policy.EngagementId,
                    new InvalidOperationException("revision mismatch"));
            }

            _policy = policy;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeApprovalRepository : IApprovalRepository
    {
        private readonly Dictionary<Guid, ApprovalRequest> _items = [];

        public bool FailNextSave { get; set; }

        public Task<ApprovalRequest?> FindAsync(
            string tenantId, Guid approvalId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.TryGetValue(approvalId, out var approval)
                && approval.TenantId == tenantId
                ? Clone(approval)
                : null);

        public Task<IReadOnlyList<ApprovalRequest>> ListPendingAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>(
                _items.Values
                    .Where(item => item.TenantId == tenantId
                        && item.EngagementId == engagementId
                        && item.Status == ApprovalStatus.Pending)
                    .Select(Clone)
                    .ToArray());

        public Task<int> CountPendingAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.Values.Count(item => item.TenantId == tenantId
                && item.Status == ApprovalStatus.Pending));

        public Task<ApprovalRequest?> FindApprovedForActionAsync(
            string tenantId,
            Guid engagementId,
            string actionName,
            ActionClass actionClass,
            string targetHost,
            int targetPort,
            DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ApprovalRequest?>(null);

        public Task AddAsync(ApprovalRequest approval, CancellationToken cancellationToken = default)
        {
            _items[approval.Id] = Clone(approval);
            return Task.CompletedTask;
        }

        public Task SaveAsync(
            ApprovalRequest approval, long expectedRevision, CancellationToken cancellationToken = default)
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new ApprovalConcurrencyException(
                    approval.Id,
                    new InvalidOperationException("revision mismatch"));
            }

            if (!_items.TryGetValue(approval.Id, out var stored)
                || stored.Revision != expectedRevision)
            {
                throw new ApprovalConcurrencyException(
                    approval.Id,
                    new InvalidOperationException("revision mismatch"));
            }

            _items[approval.Id] = Clone(approval);
            return Task.CompletedTask;
        }

        private static ApprovalRequest Clone(ApprovalRequest approval) => ApprovalRequest.Rehydrate(
            approval.TenantId,
            approval.Id,
            approval.EngagementId,
            approval.ActionName,
            approval.ActionClass,
            approval.TargetHost,
            approval.TargetPort,
            approval.RequestedBy,
            approval.RequestReason,
            approval.RequestedAtUtc,
            approval.ExpiresAtUtc,
            approval.Status,
            approval.DecidedBy,
            approval.DecidedAtUtc,
            approval.DecisionReason,
            approval.ConsumedAtUtc,
            approval.Revision);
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