using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;
using Trex.Infrastructure.Findings;

namespace Trex.Infrastructure.Tests.Findings;

public sealed class FindingServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("99999999-9999-9999-9999-999999999999");
    private static readonly Guid EvidenceId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 16, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext Reviewer = new("reviewer-1", AuditActorCategory.Human);
    private static readonly ActorContext Actor = new("operator-1", AuditActorCategory.Human);
    private const string Vector =
        "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N";
    private const string Sha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public async Task Create_review_then_verify_with_an_exact_quote()
    {
        var harness = new Harness("response body: reflected <script>alert(1)</script> ünïcode");
        var finding = await harness.CreateAsync();

        Assert.Equal(FindingStatus.Proposed, finding.Status);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "finding.created");

        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");
        var verified = await harness.Service.VerifyAsync(
            "tenant-a",
            finding.Id,
            EvidenceId,
            EvidenceDirection.Response,
            "<script>alert(1)</script> ünïcode",
            Actor,
            "corr-verify");

        Assert.Equal(FindingStatus.Verified, verified.Status);
        Assert.Equal("operator-1", verified.VerifiedBy);
        Assert.Equal(finding.OriginalClaim, verified.OriginalClaim);
        Assert.Single(verified.Evidence);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "finding.verified");

        var transitions = await harness.Service.ListTransitionsAsync("tenant-a", finding.Id);
        Assert.Equal(
            [FindingTransitionKind.Created, FindingTransitionKind.SeverityReviewed, FindingTransitionKind.Verified],
            transitions.Select(transition => transition.Kind));
    }

    [Fact]
    public async Task A_quote_that_does_not_match_is_denied_and_does_not_change_status()
    {
        var harness = new Harness("response body: reflected value");
        var finding = await harness.CreateAsync();
        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "a different quote",
                Actor,
                "corr-verify"));

        var unchanged = await harness.Service.GetAsync("tenant-a", finding.Id);
        Assert.Equal(FindingStatus.Proposed, unchanged!.Status);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "finding.verification.denied");
    }

    [Fact]
    public async Task Verification_is_denied_without_human_severity_review()
    {
        var harness = new Harness("response body: reflected value");
        var finding = await harness.CreateAsync();

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "reflected value",
                Actor,
                "corr-verify"));

        var unchanged = await harness.Service.GetAsync("tenant-a", finding.Id);
        Assert.Equal(FindingStatus.Proposed, unchanged!.Status);
    }

    [Fact]
    public async Task Missing_or_tampered_evidence_is_denied()
    {
        var harness = new Harness("response body");
        harness.Evidence.Fail = true;
        var finding = await harness.CreateAsync();
        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");

        await Assert.ThrowsAsync<EvidenceReadException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "response body",
                Actor,
                "corr-verify"));

        var unchanged = await harness.Service.GetAsync("tenant-a", finding.Id);
        Assert.Equal(FindingStatus.Proposed, unchanged!.Status);
    }

    [Fact]
    public async Task Redaction_is_respected_and_original_secrets_cannot_be_quoted()
    {
        var harness = new Harness("""{"password":"[REDACTED]"}""");
        var finding = await harness.CreateAsync();
        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "\"password\":\"super-secret\"",
                Actor,
                "corr-verify"));

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "\"password\":\"[REDACTED]\"",
                Actor,
                "corr-verify-2"));

        var unchanged = await harness.Service.GetAsync("tenant-a", finding.Id);
        Assert.Equal(FindingStatus.Proposed, unchanged!.Status);
        Assert.Equal(EvidenceCaptureStatus.Redacted, harness.Evidence.Status);
    }

    [Fact]
    public async Task Evidence_from_another_engagement_is_denied()
    {
        var harness = new Harness("response body");
        harness.Evidence.WrongEngagement = true;
        var finding = await harness.CreateAsync();
        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");

        await Assert.ThrowsAsync<EvidenceReadException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "response body",
                Actor,
                "corr-verify"));
    }

    [Fact]
    public async Task Request_side_evidence_cannot_verify()
    {
        var harness = new Harness("response body");
        var finding = await harness.CreateAsync();
        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Request,
                "response body",
                Actor,
                "corr-verify"));
    }

    [Fact]
    public async Task Evidence_for_another_host_cannot_verify()
    {
        var harness = new Harness("response body", targetHost: "other.lab.example");
        var finding = await harness.CreateAsync();
        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "response body",
                Actor,
                "corr-verify"));
    }

    [Fact]
    public async Task Manually_ingested_traffic_evidence_cannot_verify()
    {
        var harness = new Harness(
            "response body", workerId: "traffic-inspector", toolName: "traffic.link");
        var finding = await harness.CreateAsync();
        await harness.Service.ReviewSeverityAsync(
            "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review");

        await Assert.ThrowsAsync<FindingVerificationException>(
            () => harness.Service.VerifyAsync(
                "tenant-a",
                finding.Id,
                EvidenceId,
                EvidenceDirection.Response,
                "response body",
                Actor,
                "corr-verify"));
    }

    [Fact]
    public async Task Invalid_vectors_are_rejected_before_persistence()
    {
        var harness = new Harness("response");

        await Assert.ThrowsAsync<ArgumentException>(
            () => harness.Service.CreateAsync(
                Draft(vector: "CVSS:3.1/AV:N"),
                Actor,
                "corr"));
    }

    [Fact]
    public async Task Creator_cannot_review_their_own_severity()
    {
        var harness = new Harness("response body");
        var finding = await harness.CreateAsync();

        await Assert.ThrowsAsync<Trex.Domain.Governance.SelfApprovalException>(() =>
            harness.Service.ReviewSeverityAsync(
                "tenant-a", finding.Id, Vector, 9.1m, Reviewer, "corr-review"));
    }

    [Fact]
    public async Task Model_actor_cannot_review_severity()
    {
        var harness = new Harness("response body");
        var finding = await harness.CreateAsync();

        await Assert.ThrowsAsync<Trex.Application.Identity.AuthorizationDeniedException>(() =>
            harness.Service.ReviewSeverityAsync(
                "tenant-a",
                finding.Id,
                Vector,
                9.1m,
                new ActorContext("model-1", AuditActorCategory.Model),
                "corr-review"));
    }

    private static FindingDraft Draft(string vector = Vector) => new(
        "tenant-a",
        EngagementId,
        "Reflected input",
        "The target reflects unsanitized input.",
        vector,
        7.5m,
        "CWE-79",
        "app.lab.example",
        443,
        FindingSourceKind.AgentProposal,
        "worker-1");

    private sealed class Harness
    {
        public Harness(
            string content,
            string? targetHost = null,
            int? targetPort = null,
            string? workerId = null,
            string? toolName = null)
        {
            Evidence = new StubEvidenceReader(new EvidenceContent(
                EvidenceId,
                EngagementId,
                EvidenceDirection.Response,
                content,
                Sha,
                content.Length,
                content.Contains("[REDACTED]", StringComparison.Ordinal)
                    ? EvidenceCaptureStatus.Redacted
                    : EvidenceCaptureStatus.Complete,
                targetHost,
                targetPort,
                workerId,
                toolName));
            Repository = new InMemoryFindingRepository();
            Audit = new CapturingAuditLog();
            var clock = new FixedClock();
            Service = new FindingService(
                Repository,
                Evidence,
                new AuditService(Audit, clock),
                clock);
        }

        public StubEvidenceReader Evidence { get; }

        public InMemoryFindingRepository Repository { get; }

        public CapturingAuditLog Audit { get; }

        public FindingService Service { get; }

        public Task<Finding> CreateAsync() =>
            Service.CreateAsync(Draft(), Actor, "corr-create");
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class CapturingAuditLog : IAuditLog
    {
        public List<AuditEntry> Entries { get; } = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft,
            CancellationToken cancellationToken = default)
        {
            var entry = AuditEntry.Rehydrate(
                draft.TenantId,
                Entries.Count + 1,
                draft.EngagementId,
                draft.ActorId,
                draft.ActorCategory,
                draft.Action,
                draft.OccurredAtUtc,
                draft.CorrelationId,
                draft.Outcome,
                draft.Reason,
                new string('0', 64),
                new string('1', 64));
            Entries.Add(entry);
            return Task.FromResult(entry);
        }

        public Task<IReadOnlyList<AuditEntry>> ReadAsync(
            string tenantId,
            string? engagementId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(
                Entries.Where(entry => entry.TenantId == tenantId).ToArray());

        public Task<AuditVerificationResult> VerifyAsync(
            string tenantId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubEvidenceReader(EvidenceContent content) : IEvidenceReader
    {
        public bool Fail { get; set; }

        public bool WrongEngagement { get; set; }

        public EvidenceCaptureStatus Status => content.Status;

        public Task<EvidenceContent> ReadAsync(
            string tenantId,
            Guid engagementId,
            Guid evidenceId,
            EvidenceDirection direction,
            CancellationToken cancellationToken = default)
        {
            if (Fail)
            {
                throw new EvidenceReadException("Evidence hash does not match.");
            }

            if (WrongEngagement || engagementId != content.EngagementId)
            {
                throw new EvidenceReadException("Evidence belongs to a different engagement.");
            }

            return Task.FromResult(content with { Direction = direction });
        }
    }

    private sealed class InMemoryFindingRepository : IFindingRepository
    {
        private readonly Dictionary<(string Tenant, Guid Id), Finding> _findings = [];
        private readonly List<FindingTransition> _transitions = [];

        public Task AddAsync(Finding finding, CancellationToken cancellationToken = default)
        {
            _findings[(finding.TenantId, finding.Id)] = finding;
            return Task.CompletedTask;
        }

        public Task<Finding?> FindAsync(
            string tenantId,
            Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                _findings.TryGetValue((tenantId, findingId), out var finding) ? finding : null);

        public Task SaveAsync(
            Finding finding,
            long expectedRevision,
            CancellationToken cancellationToken = default)
        {
            _ = expectedRevision;
            if (!_findings.ContainsKey((finding.TenantId, finding.Id)))
            {
                throw new FindingConcurrencyException("missing");
            }

            _findings[(finding.TenantId, finding.Id)] = finding;
            return Task.CompletedTask;
        }

        public Task AddTransitionAsync(
            FindingTransition transition,
            CancellationToken cancellationToken = default)
        {
            _transitions.Add(transition);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Finding>> ListForEngagementAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Finding>>(
                _findings.Values
                    .Where(finding => finding.TenantId == tenantId
                        && finding.EngagementId == engagementId)
                    .ToArray());

        public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
            string tenantId,
            Guid findingId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingTransition>>(
                _transitions
                    .Where(transition => transition.TenantId == tenantId
                        && transition.FindingId == findingId)
                    .ToArray());

        public Task AddRetestAsync(
            FindingRetest retest,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
            string tenantId,
            Guid findingId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}