using System.Net;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Governance.Tests.Scope;

public sealed class ScopeEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly ActorContext Actor = new("human-1", AuditActorCategory.Human);

    [Fact]
    public async Task Exact_domain_allow_is_audited()
    {
        var (evaluator, audit) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example", 443)]),
            Resolver(("app.lab.example", ["93.184.216.34"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.True(decision.IsAllowed, decision.Reason);
        Assert.Equal("app.lab.example", decision.Target!.Host);
        Assert.Equal(["93.184.216.34"], decision.ResolvedAddresses);
        Assert.Equal("app.lab.example", decision.MatchedRule!.Pattern);
        var entry = Assert.Single(audit.Entries);
        Assert.Equal("scope.evaluated", entry.Action);
        Assert.Equal(AuditOutcome.Allowed, entry.Outcome);
        Assert.Equal("tenant-a", entry.TenantId);
        Assert.Equal(EngagementId.ToString("D"), entry.EngagementId);
    }

    [Fact]
    public async Task Private_addresses_are_filtered_from_a_domain_allow()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example", 443)]),
            Resolver(("app.lab.example", ["93.184.216.34", "10.0.0.5"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.True(decision.IsAllowed, decision.Reason);
        Assert.Equal(["93.184.216.34"], decision.ResolvedAddresses);
    }

    [Fact]
    public async Task Private_only_resolution_is_denied_for_a_domain_allow()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example", 443)]),
            Resolver(("app.lab.example", ["10.0.0.5", "127.0.0.1"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Contains("no resolved address is allowed", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explicit_cidr_rule_authorizes_a_private_address()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [ScopeRule.Create(ScopeListKind.Allow, "10.0.0.0/24")]),
            Resolver(("app.lab.example", ["10.0.0.5"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.True(decision.IsAllowed, decision.Reason);
        Assert.Equal(["10.0.0.5"], decision.ResolvedAddresses);
    }

    [Fact]
    public async Task Denylist_takes_precedence_over_allowlist()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(
                allow: [ScopeRule.Create(ScopeListKind.Allow, "*.lab.example")],
                deny: [ScopeRule.Create(ScopeListKind.Deny, "app.lab.example")]),
            Resolver(("app.lab.example", ["10.0.0.5"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Equal(ScopeListKind.Deny, decision.MatchedRule!.ListKind);
        Assert.Contains("denylist", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Default_deny_applies_when_no_rule_matches()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example")]),
            Resolver(("other.lab.example", ["10.0.0.9"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "other.lab.example", 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Null(decision.MatchedRule);
        Assert.Contains("Default deny", decision.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a.example.com", true)]
    [InlineData("b.a.example.com", true)]
    [InlineData("example.com", false)]
    [InlineData("evilexample.com", false)]
    public async Task Wildcard_scope_is_enforced(string host, bool expected)
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [ScopeRule.Create(ScopeListKind.Allow, "*.example.com")]),
            Resolver((host, ["93.184.216.34"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, host, 443, Actor, "corr");

        Assert.Equal(expected, decision.IsAllowed);
    }

    [Fact]
    public async Task Ip_and_cidr_rules_use_the_resolved_address_set()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [
                ScopeRule.Create(ScopeListKind.Allow, "10.0.0.0/24"),
                ScopeRule.Create(ScopeListKind.Allow, "2001:db8::/32")
            ]),
            Resolver(("dual.lab.example", ["10.0.0.7", "2001:db8::7"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "dual.lab.example", 443, Actor, "corr");

        Assert.True(decision.IsAllowed, decision.Reason);
        Assert.Equal(["10.0.0.7", "2001:db8::7"], decision.ResolvedAddresses);
    }

    [Fact]
    public async Task Port_mismatch_is_denied()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example", 443)]),
            Resolver(("app.lab.example", ["10.0.0.5"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 80, Actor, "corr");

        Assert.False(decision.IsAllowed);
    }

    [Fact]
    public async Task No_current_approval_is_denied()
    {
        var (evaluator, audit) = CreateEvaluator(null, Resolver());

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Contains("No approved", decision.Reason, StringComparison.Ordinal);
        Assert.Equal(AuditOutcome.Denied, Assert.Single(audit.Entries).Outcome);
    }

    [Fact]
    public async Task Expired_or_future_window_is_denied()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(
                allow: [Rule("app.lab.example")],
                validFrom: Now.AddHours(-3),
                validUntil: Now.AddHours(-2)),
            Resolver(("app.lab.example", ["10.0.0.5"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Contains("not valid", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Resolution_failure_is_denied()
    {
        var resolver = new DelegateResolver(host =>
            throw new ScopeResolutionException(host, new InvalidOperationException("NXDOMAIN")));
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example")]),
            resolver);

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Contains("could not be resolved", decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://evil.example")]
    [InlineData("*.example.com")]
    [InlineData("10.0.0.0/24")]
    [InlineData("bad_host")]
    public async Task Malformed_targets_are_denied(string host)
    {
        var (evaluator, audit) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example")]),
            Resolver());

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, host, 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Contains("Malformed", decision.Reason, StringComparison.Ordinal);
        Assert.Equal(AuditOutcome.Denied, Assert.Single(audit.Entries).Outcome);
    }

    [Fact]
    public async Task Dns_change_is_observed_on_every_decision()
    {
        var answers = new Queue<string[]>([
            ["10.0.0.5"],
            ["10.0.0.6"]
        ]);
        var resolver = new DelegateResolver(host => [IPAddress.Parse(answers.Dequeue()[0])]);
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [ScopeRule.Create(ScopeListKind.Allow, "10.0.0.5")]),
            resolver);

        var first = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr-1");
        var second = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr-2");

        Assert.True(first.IsAllowed, first.Reason);
        Assert.Equal(["10.0.0.5"], first.ResolvedAddresses);
        Assert.False(second.IsAllowed);
        Assert.Equal(["10.0.0.6"], second.ResolvedAddresses);
        Assert.Equal(2, resolver.Calls);
    }

    [Fact]
    public async Task Excessive_address_count_is_denied()
    {
        var addresses = Enumerable.Range(1, 20).Select(index => $"10.0.0.{index}").ToArray();
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [ScopeRule.Create(ScopeListKind.Allow, "10.0.0.0/24")]),
            Resolver(("app.lab.example", addresses)));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.False(decision.IsAllowed);
        Assert.Contains("more than", decision.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Decision_is_time_bounded()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example")]),
            Resolver(("app.lab.example", ["10.0.0.5"])));

        var decision = await evaluator.EvaluateAsync(
            "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr");

        Assert.Equal(Now, decision.EvaluatedAtUtc);
        Assert.Equal(Now.AddSeconds(30), decision.ExpiresAtUtc);
        Assert.False(decision.IsExpiredAt(Now.AddSeconds(29)));
        Assert.True(decision.IsExpiredAt(Now.AddSeconds(31)));
    }

    [Fact]
    public async Task Audit_failure_fails_closed()
    {
        var (evaluator, _) = CreateEvaluator(
            ApprovedRoe(allow: [Rule("app.lab.example")]),
            Resolver(("app.lab.example", ["10.0.0.5"])),
            throwingAudit: true);

        await Assert.ThrowsAsync<AuditWriteFailedException>(
            () => evaluator.EvaluateAsync(
                "tenant-a", EngagementId, "app.lab.example", 443, Actor, "corr"));
    }

    private static (ScopeEvaluator Evaluator, CapturingAuditLog Audit) CreateEvaluator(
        RulesOfEngagement? roe,
        IScopeResolver resolver,
        bool throwingAudit = false)
    {
        var audit = new CapturingAuditLog();
        IAuditLog log = throwingAudit ? new ThrowingAuditLog() : audit;
        var evaluator = new ScopeEvaluator(
            new FakeRoeRepository(roe),
            resolver,
            new AuditService(log, new FixedClock()),
            new FixedClock(),
            new ScopeEvaluationOptions());
        return (evaluator, audit);
    }

    private static ScopeRule Rule(string pattern, int? port = null) =>
        ScopeRule.Create(
            ScopeListKind.Allow,
            pattern,
            port is null ? null : PortRange.Create(port.Value, port.Value));

    private static RulesOfEngagement ApprovedRoe(
        IReadOnlyList<ScopeRule> allow,
        IReadOnlyList<ScopeRule>? deny = null,
        DateTimeOffset? validFrom = null,
        DateTimeOffset? validUntil = null)
    {
        var roe = RulesOfEngagement.CreateDraft(
            "tenant-a",
            EngagementId,
            1,
            null,
            "Example Customer Security",
            new string('a', 64),
            "signature-id=123",
            validFrom ?? Now.AddHours(-1),
            validUntil ?? Now.AddHours(2),
            "UTC",
            allow,
            deny ?? [],
            [ActionClass.Passive, ActionClass.ActiveRead],
            [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "human-1",
            Now,
            Guid.NewGuid());
        var approvalTime = validFrom.HasValue && validFrom.Value < Now ? validFrom.Value : Now;
        roe.Approve("reviewer-1", AuditActorCategory.Human, approvalTime, "corr-approve");
        return roe;
    }

    private static DelegateResolver Resolver(params (string Host, string[] Addresses)[] answers)
    {
        var map = answers.ToDictionary(
            answer => answer.Host,
            answer => (IReadOnlyList<IPAddress>)answer.Addresses.Select(IPAddress.Parse).ToArray(),
            StringComparer.Ordinal);
        return new DelegateResolver(host => map.TryGetValue(host, out var addresses)
            ? addresses
            : throw new ScopeResolutionException(host, new InvalidOperationException("NXDOMAIN")));
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class DelegateResolver(Func<string, IReadOnlyList<IPAddress>> resolve) : IScopeResolver
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(resolve(host));
        }
    }

    private sealed class FakeRoeRepository(RulesOfEngagement? current) : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId,
            Guid engagementId,
            int version,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(current is not null
                && current.TenantId == tenantId
                && current.EngagementId == engagementId
                && current.Version == version
                ? current
                : null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(current?.TenantId == tenantId && current.EngagementId == engagementId
                ? current
                : null);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(current?.TenantId == tenantId
                && current.EngagementId == engagementId
                && current.Status == RoeStatus.Approved
                ? current
                : null);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>(
                current?.TenantId == tenantId && current.EngagementId == engagementId
                    ? [current]
                    : []);

        public Task AddAsync(RulesOfEngagement roe, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            RulesOfEngagement roe,
            long expectedRevision,
            CancellationToken cancellationToken = default) =>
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