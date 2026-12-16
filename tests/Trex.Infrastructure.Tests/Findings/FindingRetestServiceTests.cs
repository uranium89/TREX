using System.Net;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;
using Trex.Domain.Governance;
using Trex.Domain.Scope;
using Trex.Infrastructure.Findings;

namespace Trex.Infrastructure.Tests.Findings;

public sealed class FindingRetestServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid RetestEvidenceId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 18, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Actor = new("operator-1", AuditActorCategory.Human);
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";
    private const string Sha = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";
    private const string RetestQuote = "retest response: still vulnerable";

    [Theory]
    [InlineData(FindingRetestResult.StillReproducible)]
    [InlineData(FindingRetestResult.Fixed)]
    public async Task Evidence_backed_results_are_appended(FindingRetestResult result)
    {
        var harness = new Harness();
        var retest = await harness.RetestAsync(new FindingRetestRequest(
            result, "http-probe", 3, ActionClass.Passive,
            RetestEvidenceId, EvidenceDirection.Response, RetestQuote));

        Assert.Equal(result, retest.Result);
        Assert.NotNull(retest.Evidence);
        Assert.Equal(RetestEvidenceId, retest.Evidence!.EvidenceId);
        Assert.EndsWith(":v1", retest.RoeReference, StringComparison.Ordinal);
        Assert.Single(harness.Repository.Retests);
        Assert.Contains(harness.Repository.Transitions, transition =>
            transition.Kind == FindingTransitionKind.Retest);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "finding.retest.completed");
        Assert.Equal(FindingStatus.Verified, harness.Finding.Status);
        Assert.Equal("original finding claim", harness.Finding.OriginalClaim);
    }

    [Fact]
    public async Task CannotConfirm_is_allowed_without_evidence_when_explained()
    {
        var harness = new Harness();
        var retest = await harness.RetestAsync(new FindingRetestRequest(
            FindingRetestResult.CannotConfirm, "http-probe", 3, ActionClass.Passive,
            Notes: "The target was unavailable during the retest window."));

        Assert.Equal(FindingRetestResult.CannotConfirm, retest.Result);
        Assert.Null(retest.Evidence);
    }

    [Fact]
    public async Task CannotConfirm_requires_an_explanation()
    {
        var harness = new Harness();

        await Assert.ThrowsAsync<ArgumentException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.CannotConfirm, "http-probe", 3, ActionClass.Passive)));
    }

    [Fact]
    public async Task Evidence_backed_results_require_a_quote_that_matches()
    {
        var harness = new Harness();

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.Fixed, "http-probe", 3, ActionClass.Passive,
                RetestEvidenceId, EvidenceDirection.Response, "not present")));
        Assert.Empty(harness.Repository.Retests);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "finding.retest.denied");
    }

    [Fact]
    public async Task Evidence_backed_results_require_evidence()
    {
        var harness = new Harness();

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.StillReproducible, "http-probe", 3, ActionClass.Passive)));
    }

    [Fact]
    public async Task Missing_or_tampered_evidence_is_denied()
    {
        var harness = new Harness();
        harness.Evidence.Fail = true;

        await Assert.ThrowsAsync<EvidenceReadException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.Fixed, "http-probe", 3, ActionClass.Passive,
                RetestEvidenceId, EvidenceDirection.Response, RetestQuote)));
    }

    [Fact]
    public async Task An_expired_authorization_denies_the_retest()
    {
        var harness = new Harness(roeExpired: true);

        await Assert.ThrowsAsync<RetestAuthorizationException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.CannotConfirm, "http-probe", 3, ActionClass.Passive,
                Notes: "expired")));
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "finding.retest.denied");
    }

    [Fact]
    public async Task Out_of_scope_findings_are_denied()
    {
        var harness = new Harness(host: "other.lab.example");

        await Assert.ThrowsAsync<RetestAuthorizationException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.CannotConfirm, "http-probe", 3, ActionClass.Passive,
                Notes: "out of scope")));
    }

    [Fact]
    public async Task Approval_required_policy_denies_until_approved()
    {
        var harness = new Harness(passiveMode: ApprovalMode.RequireApproval);

        await Assert.ThrowsAsync<RetestAuthorizationException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.CannotConfirm, "http-probe", 3, ActionClass.Passive,
                Notes: "awaiting approval")));
    }

    [Fact]
    public async Task Only_verified_findings_can_be_retested()
    {
        var harness = new Harness(verifyFinding: false);

        await Assert.ThrowsAsync<RetestAuthorizationException>(
            () => harness.RetestAsync(new FindingRetestRequest(
                FindingRetestResult.CannotConfirm, "http-probe", 3, ActionClass.Passive,
                Notes: "not verified")));
    }

    [Fact]
    public async Task Cancellation_is_propagated()
    {
        var harness = new Harness();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => harness.RetestAsync(
                new FindingRetestRequest(
                    FindingRetestResult.CannotConfirm, "http-probe", 3, ActionClass.Passive,
                    Notes: "cancel"),
                cancellation.Token));
    }

    private sealed class Harness
    {
        public Harness(
            bool roeExpired = false,
            string host = "app.lab.example",
            ApprovalMode passiveMode = ApprovalMode.AutoAllow,
            bool verifyFinding = true)
        {
            var roe = roeExpired ? ExpiredRoe() : ApprovedRoe();
            var clock = new FixedClock();
            Audit = new CapturingAuditLog();
            var audit = new AuditService(Audit, clock);
            var roeRepository = new FakeRoeRepository(roe);
            var resolver = new DelegateResolver(candidate => candidate == "app.lab.example"
                ? [IPAddress.Parse("93.184.216.34")]
                : throw new ScopeResolutionException(candidate, new InvalidOperationException("NXDOMAIN")));
            var scope = new ScopeEvaluator(
                roeRepository, resolver, audit, clock, new ScopeEvaluationOptions());
            var policy = new ActionPolicyEvaluator(
                new FakePolicyRepository(passiveMode),
                roeRepository,
                new FakeApprovalRepository(),
                scope,
                audit,
                clock);
            Evidence = new StubEvidenceReader(RetestEvidenceId, EngagementId);
            Repository = new InMemoryFindingRepository();
            Finding = CreateFinding(host);
            if (verifyFinding)
            {
                Finding.ReviewSeverity(Vector, 9.1m, "severity-reviewer", Now);
                Finding.Verify(
                    new FindingEvidenceProof(
                        Guid.NewGuid(), EvidenceDirection.Response, Sha, "original evidence", Now),
                    "verifier",
                    Now);
            }

            Repository.Findings[(Finding.TenantId, Finding.Id)] = Finding;
            Service = new FindingRetestService(
                Repository, Evidence, roeRepository, policy, audit, clock);
        }

        public InMemoryFindingRepository Repository { get; }

        public StubEvidenceReader Evidence { get; }

        public CapturingAuditLog Audit { get; }

        public Finding Finding { get; }

        public FindingRetestService Service { get; }

        public Task<FindingRetest> RetestAsync(
            FindingRetestRequest request,
            CancellationToken cancellationToken = default) =>
            Service.RetestAsync("tenant-a", Finding.Id, request, Actor, "corr", cancellationToken);
    }

    private static Finding CreateFinding(string host)
    {
        var finding = Finding.Create(
            Guid.NewGuid(),
            "tenant-a",
            EngagementId,
            "Reflected input",
            "original finding claim",
            Vector,
            7.5m,
            "CWE-79",
            host,
            443,
            FindingSourceKind.AgentProposal,
            "worker-1",
            "creator",
            Now);
        return finding;
    }

    private static RulesOfEngagement ApprovedRoe()
    {
        var roe = RulesOfEngagement.CreateDraft(
            "tenant-a", EngagementId, 1, null, "customer", new string('a', 64), "signed",
            Now.AddHours(-1), Now.AddHours(4), "UTC",
            [ScopeRule.Create(ScopeListKind.Allow, "app.lab.example")], [],
            [ActionClass.Passive], [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "author", Now.AddHours(-2), Guid.NewGuid());
        roe.Approve("approver", AuditActorCategory.Human, Now.AddMinutes(-30), "corr");
        return roe;
    }

    private static RulesOfEngagement ExpiredRoe() =>
        RulesOfEngagement.Rehydrate(
            "tenant-a", Guid.NewGuid(), EngagementId, 1, null, RoeStatus.Approved,
            "customer", new string('a', 64), "signed",
            Now.AddDays(-2), Now.AddDays(-1), "UTC",
            [ScopeRule.Create(ScopeListKind.Allow, "app.lab.example")], [],
            [ActionClass.Passive], [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "author", Now.AddDays(-2), "approver", Now.AddDays(-2), "corr", 1);

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class DelegateResolver(Func<string, IReadOnlyList<IPAddress>> resolve) : IScopeResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host, CancellationToken cancellationToken = default) =>
            Task.FromResult(resolve(host));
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

    private sealed class FakeRoeRepository(RulesOfEngagement roe) : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId, Guid engagementId, int version,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(version == roe.Version ? roe : null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe.Status == RoeStatus.Approved ? roe : null);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>([roe]);

        public Task AddAsync(
            RulesOfEngagement rules, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            RulesOfEngagement rules, long expectedRevision,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakePolicyRepository(ApprovalMode passiveMode) : IActionPolicyRepository
    {
        private readonly ActionPolicy _policy = ActionPolicy.Create(
            "tenant-a", EngagementId,
            new Dictionary<ActionClass, ApprovalMode>
            {
                [ActionClass.Passive] = passiveMode,
                [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
                [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
                [ActionClass.Destructive] = ApprovalMode.RequireApproval
            },
            Now, "human-1");

        public Task<ActionPolicy?> FindAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ActionPolicy?>(_policy);

        public Task AddAsync(ActionPolicy policy, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            ActionPolicy policy, long expectedRevision,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeApprovalRepository : IApprovalRepository
    {
        public Task<ApprovalRequest?> FindAsync(
            string tenantId, Guid approvalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ApprovalRequest?>(null);

        public Task<IReadOnlyList<ApprovalRequest>> ListPendingAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ApprovalRequest>>([]);

        public Task<int> CountPendingAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<ApprovalRequest?> FindApprovedForActionAsync(
            string tenantId, Guid engagementId, string actionName, ActionClass actionClass,
            string targetHost, int targetPort, DateTimeOffset now,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ApprovalRequest?>(null);

        public Task AddAsync(ApprovalRequest approval, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            ApprovalRequest approval, long expectedRevision,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubEvidenceReader(Guid evidenceId, Guid engagementId) : IEvidenceReader
    {
        public bool Fail { get; set; }

        public Task<EvidenceContent> ReadAsync(
            string tenantId, Guid requestedEngagement, Guid requestedEvidence,
            EvidenceDirection direction, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail)
            {
                throw new EvidenceReadException("Evidence hash does not match.");
            }

            if (requestedEngagement != engagementId || requestedEvidence != evidenceId)
            {
                throw new EvidenceReadException("Evidence is unavailable.");
            }

            return Task.FromResult(new EvidenceContent(
                evidenceId,
                engagementId,
                direction,
                "retest response: still vulnerable",
                Sha,
                32,
                EvidenceCaptureStatus.Complete));
        }
    }

    private sealed class InMemoryFindingRepository : IFindingRepository
    {
        public Dictionary<(string Tenant, Guid Id), Finding> Findings { get; } = [];

        public List<FindingTransition> Transitions { get; } = [];

        public List<FindingRetest> Retests { get; } = [];

        public Task AddAsync(Finding finding, CancellationToken cancellationToken = default)
        {
            Findings[(finding.TenantId, finding.Id)] = finding;
            return Task.CompletedTask;
        }

        public Task<Finding?> FindAsync(
            string tenantId, Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                Findings.TryGetValue((tenantId, findingId), out var finding) ? finding : null);

        public Task SaveAsync(
            Finding finding, long expectedRevision,
            CancellationToken cancellationToken = default)
        {
            Findings[(finding.TenantId, finding.Id)] = finding;
            return Task.CompletedTask;
        }

        public Task AddTransitionAsync(
            FindingTransition transition, CancellationToken cancellationToken = default)
        {
            Transitions.Add(transition);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Finding>> ListForEngagementAsync(
            string tenantId, Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Finding>>(
                Findings.Values.Where(finding => finding.TenantId == tenantId).ToArray());

        public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
            string tenantId, Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingTransition>>(
                Transitions.Where(transition => transition.FindingId == findingId).ToArray());

        public Task AddRetestAsync(
            FindingRetest retest, CancellationToken cancellationToken = default)
        {
            Retests.Add(retest);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
            string tenantId, Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingRetest>>(
                Retests.Where(retest => retest.FindingId == findingId).ToArray());
    }
}