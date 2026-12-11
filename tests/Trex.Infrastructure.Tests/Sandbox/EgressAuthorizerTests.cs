using System.Net;

using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Application.Sandbox;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;
using Trex.Infrastructure.Scope;

namespace Trex.Infrastructure.Tests.Sandbox;

public sealed class EgressAuthorizerTests
{
    private static readonly Guid EngagementId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task An_allowlisted_target_is_allowed_and_audited()
    {
        var audit = new CapturingAuditLog();
        var authorizer = CreateAuthorizer(
            ApprovedRoe("127.0.0.1"),
            new ScriptedResolver([IPAddress.Loopback]),
            audit);

        var result = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "target.test", 443, "corr-1");

        Assert.True(result.IsAllowed);
        Assert.Equal("scope", result.DestinationKind);
        Assert.Contains(IPAddress.Loopback, result.ConnectAddresses);
        Assert.Contains(audit.Entries, entry => entry.Action == "scope.evaluated"
            && entry.Outcome == AuditOutcome.Allowed);
    }

    [Fact]
    public async Task An_out_of_scope_target_is_denied_with_a_reason()
    {
        var audit = new CapturingAuditLog();
        var authorizer = CreateAuthorizer(
            ApprovedRoe("10.0.0.1"),
            new ScriptedResolver([IPAddress.Loopback]),
            audit);

        var result = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "target.test", 443, "corr-2");

        Assert.False(result.IsAllowed);
        Assert.Contains("Default deny", result.Reason, StringComparison.Ordinal);
        Assert.Empty(result.ConnectAddresses);
        Assert.Contains(audit.Entries, entry => entry.Action == "scope.evaluated"
            && entry.Outcome == AuditOutcome.Denied);
    }

    [Fact]
    public async Task An_explicitly_configured_model_endpoint_is_allowed()
    {
        var audit = new CapturingAuditLog();
        var authorizer = CreateAuthorizer(
            ApprovedRoe("10.0.0.1"),
            new ScriptedResolver([IPAddress.Loopback]),
            audit,
            ModelEndpoint.Create("models.local", 11434));

        var result = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "models.local", 11434, "corr-3");

        Assert.True(result.IsAllowed);
        Assert.Equal("model", result.DestinationKind);
        Assert.Contains(audit.Entries, entry => entry.Action == "egress.model.allowed");
    }

    [Fact]
    public async Task A_model_endpoint_without_a_resolvable_address_is_denied()
    {
        var audit = new CapturingAuditLog();
        var authorizer = CreateAuthorizer(
            ApprovedRoe("127.0.0.1"),
            new FailingResolver(),
            audit,
            ModelEndpoint.Create("models.local", 11434));

        var result = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "models.local", 11434, "corr-4");

        Assert.False(result.IsAllowed);
        Assert.Contains(audit.Entries, entry => entry.Action == "egress.model.denied");
    }

    [Fact]
    public async Task Dns_is_resolved_per_decision_and_the_changed_answer_is_used()
    {
        var resolver = new ScriptedResolver(
            [IPAddress.Parse("127.0.0.1")],
            [IPAddress.Parse("127.0.0.2")]);
        var authorizer = CreateAuthorizer(ApprovedRoe("127.0.0.0/8"), resolver, new CapturingAuditLog());

        var first = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "changing.test", 443, "corr-5");
        var second = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "changing.test", 443, "corr-6");

        Assert.True(first.IsAllowed);
        Assert.True(second.IsAllowed);
        Assert.Equal([IPAddress.Parse("127.0.0.1")], first.ConnectAddresses);
        Assert.Equal([IPAddress.Parse("127.0.0.2")], second.ConnectAddresses);
        Assert.Equal(2, resolver.Calls);
    }

    [Fact]
    public async Task An_ipv4_mapped_ipv6_literal_is_normalized()
    {
        var authorizer = CreateAuthorizer(
            ApprovedRoe("127.0.0.1"),
            new ScriptedResolver([IPAddress.Parse("::ffff:127.0.0.1")]),
            new CapturingAuditLog());

        var result = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "::ffff:127.0.0.1", 8443, "corr-7");

        Assert.True(result.IsAllowed);
        Assert.Equal([IPAddress.Loopback], result.ConnectAddresses);
    }

    [Fact]
    public async Task Real_dns_resolution_for_localhost_is_allowed_by_the_resolved_address()
    {
        var authorizer = CreateAuthorizer(
            ApprovedRoe("127.0.0.1"),
            new DnsScopeResolver(),
            new CapturingAuditLog());

        var result = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, "localhost", 8080, "corr-8");

        Assert.True(result.IsAllowed);
        Assert.Contains(IPAddress.Loopback, result.ConnectAddresses);
    }

    [Theory]
    [InlineData("evil.test/path")]
    [InlineData("user@evil.test")]
    [InlineData("*.evil.test")]
    [InlineData("10.0.0.0/8")]
    public async Task Ambiguous_or_range_targets_are_denied(string host)
    {
        var authorizer = CreateAuthorizer(
            ApprovedRoe("127.0.0.1"),
            new ScriptedResolver([IPAddress.Loopback]),
            new CapturingAuditLog());

        var result = await authorizer.AuthorizeAsync(
            "tenant-a", EngagementId, host, 443, "corr-9");

        Assert.False(result.IsAllowed);
    }

    private static EgressAuthorizer CreateAuthorizer(
        RulesOfEngagement roe,
        IScopeResolver resolver,
        CapturingAuditLog audit,
        params ModelEndpoint[] endpoints)
    {
        var clock = new FixedClock();
        var scope = new ScopeEvaluator(
            new FakeRoeRepository(roe),
            resolver,
            new AuditService(audit, clock),
            clock,
            new ScopeEvaluationOptions());
        return new EgressAuthorizer(
            scope,
            resolver,
            new ModelEndpointOptions { Endpoints = endpoints },
            new AuditService(audit, clock),
            clock);
    }

    private static RulesOfEngagement ApprovedRoe(params string[] allowPatterns)
    {
        var allow = allowPatterns
            .Select(pattern => ScopeRule.Create(ScopeListKind.Allow, pattern))
            .ToArray();
        var roe = RulesOfEngagement.CreateDraft(
            "tenant-a",
            EngagementId,
            version: 1,
            amendsVersion: null,
            authorizingParty: "customer",
            documentHash: new string('a', 64),
            signatureMetadata: "signed",
            validFromUtc: Now.AddHours(-1),
            validUntilUtc: Now.AddHours(4),
            timeZoneId: "UTC",
            allowRules: allow,
            denyRules: [],
            permittedActionClasses: [ActionClass.Passive],
            rateLimits: [RateLimit.Create("tools", 100, TimeSpan.FromMinutes(1))],
            actorId: "author",
            createdAtUtc: Now.AddHours(-2));
        roe.Approve("approver", AuditActorCategory.Human, Now.AddMinutes(-30), "approve-1");
        return roe;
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

    private sealed class FakeRoeRepository(RulesOfEngagement roe) : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId,
            Guid engagementId,
            int version,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(
                roe.TenantId == tenantId && roe.EngagementId == engagementId && roe.Version == version
                    ? roe
                    : null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(
                roe.TenantId == tenantId && roe.EngagementId == engagementId ? roe : null);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(
                roe.TenantId == tenantId
                && roe.EngagementId == engagementId
                && roe.Status == RoeStatus.Approved
                    ? roe
                    : null);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>([roe]);

        public Task AddAsync(
            RulesOfEngagement rules,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(
            RulesOfEngagement rules,
            long expectedRevision,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class ScriptedResolver(params IReadOnlyList<IPAddress>[] answers) : IScopeResolver
    {
        private readonly Queue<IReadOnlyList<IPAddress>> _answers = new(answers);

        public int Calls { get; private set; }

        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            var answer = _answers.Count > 0
                ? _answers.Dequeue()
                : [IPAddress.Loopback];
            return Task.FromResult(answer);
        }
    }

    private sealed class FailingResolver : IScopeResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken cancellationToken = default) =>
            throw new ScopeResolutionException(host, new InvalidOperationException("no dns"));
    }
}