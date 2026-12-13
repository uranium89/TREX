using Trex.Application.Audit;
using Trex.Application.Findings;
using Trex.Application.Identity;
using Trex.Application.Integrations;
using Trex.Application.Time;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Domain.Findings;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Integrations;

public sealed class TicketSyncServiceTests
{
    private static readonly Guid EngagementId = Guid.Parse("abababab-abab-abab-abab-abababababab");
    private static readonly Guid FindingId = Guid.Parse("cdcdcdcd-cdcd-cdcd-cdcd-cdcdcdcdcdcd");
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 3, 0, 0, TimeSpan.Zero);
    private static readonly AuthenticatedUser Admin =
        AuthenticatedUser.Create("admin-1", "tenant-a", [TrexRole.Admin]);
    private static readonly AuthenticatedUser Operator =
        AuthenticatedUser.Create("operator-1", "tenant-a", [TrexRole.Operator]);

    [Fact]
    public async Task Creates_one_ticket_and_is_idempotent_on_replay()
    {
        var harness = new Harness();
        var first = await harness.Service.SyncAsync(
            Admin, "tenant-a", FindingId, TicketProvider.Jira, "corr");
        var second = await harness.Service.SyncAsync(
            Admin, "tenant-a", FindingId, TicketProvider.Jira, "corr-2");

        Assert.False(first.AlreadyLinked);
        Assert.True(second.AlreadyLinked);
        Assert.Equal(1, harness.Connector.Calls);
        Assert.Single(harness.Links.Items);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "integration.ticket.created");
    }

    [Fact]
    public async Task Transient_connector_failures_are_retried_within_the_bound()
    {
        var harness = new Harness();
        harness.Connector.Failures = 2;

        var result = await harness.Service.SyncAsync(
            Admin, "tenant-a", FindingId, TicketProvider.Jira, "corr");

        Assert.Equal(3, result.Attempts);
        Assert.Equal(3, harness.Connector.Calls);
    }

    [Fact]
    public async Task Persistent_failures_are_audited_and_stop()
    {
        var harness = new Harness();
        harness.Connector.Failures = 10;

        await Assert.ThrowsAsync<TicketConnectorException>(
            () => harness.Service.SyncAsync(Admin, "tenant-a", FindingId, TicketProvider.Jira, "corr"));
        Assert.Equal(3, harness.Connector.Calls);
        Assert.Contains(harness.Audit.Entries, entry => entry.Action == "integration.ticket.failed");
    }

    [Fact]
    public async Task Missing_token_and_unauthorized_users_are_denied()
    {
        var harness = new Harness();
        harness.Token.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.Service.SyncAsync(Admin, "tenant-a", FindingId, TicketProvider.Jira, "corr"));

        harness.Token.Fail = false;
        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.SyncAsync(Operator, "tenant-a", FindingId, TicketProvider.Jira, "corr"));
    }

    [Fact]
    public async Task No_connection_or_tenant_mismatch_is_denied()
    {
        var harness = new Harness();
        await Assert.ThrowsAsync<TicketConnectorException>(
            () => harness.Service.SyncAsync(
                Admin, "tenant-a", FindingId, TicketProvider.ServiceNow, "corr"));

        var other = AuthenticatedUser.Create("admin-2", "tenant-b", [TrexRole.Admin]);
        await Assert.ThrowsAsync<AuthorizationDeniedException>(
            () => harness.Service.SyncAsync(other, "tenant-a", FindingId, TicketProvider.Jira, "corr"));
    }

    private sealed class Harness
    {
        public Harness()
        {
            Audit = new CapturingAuditLog();
            Links = new InMemoryLinkRepository();
            Connector = new FakeConnector();
            Token = new FakeTokenSource();
            var clock = new FixedClock();
            Service = new TicketSyncService(
                new FakeFindingRepository(),
                new FakeConnectionRepository(),
                Links,
                Connector,
                Token,
                new RbacAuthorizationService(),
                new AuditService(Audit, clock),
                clock);
        }

        public CapturingAuditLog Audit { get; }

        public InMemoryLinkRepository Links { get; }

        public FakeConnector Connector { get; }

        public FakeTokenSource Token { get; }

        public TicketSyncService Service { get; }
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeFindingRepository : IFindingRepository
    {
        private readonly Finding _finding = CreateFinding();

        public Task AddAsync(Finding finding, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Finding?> FindAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Finding?>(findingId == FindingId ? _finding : null);

        public Task SaveAsync(
            Finding finding, long expectedRevision, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task AddTransitionAsync(
            FindingTransition transition, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Finding>> ListForEngagementAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Finding>>([_finding]);

        public Task<IReadOnlyList<FindingTransition>> ListTransitionsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingTransition>>([]);

        public Task AddRetestAsync(
            FindingRetest retest, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<FindingRetest>> ListRetestsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<FindingRetest>>([]);

        private static Finding CreateFinding()
        {
            var finding = Finding.Create(
                FindingId, "tenant-a", EngagementId, "Reflected input", "summary",
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                9.1m, "CWE-79", "app.lab.example", 443,
                FindingSourceKind.AgentProposal, "worker-1", "creator", Now);
            finding.ReviewSeverity(
                "CVSS:4.0/AV:N/AC:L/AT:N/PR:N/UI:N/VC:H/VI:H/VA:H/SC:N/SI:N/SA:N",
                9.1m, "reviewer", Now);
            finding.Verify(
                new FindingEvidenceProof(
                    Guid.NewGuid(), EvidenceDirection.Response, new string('a', 64),
                    "evidence quote", Now),
                "verifier", Now);
            return finding;
        }
    }

    private sealed class FakeConnectionRepository : ITicketConnectionRepository
    {
        private readonly TicketConnection _connection = new(
            "tenant-a", TicketProvider.Jira, "https://jira.test", "SEC", "jira-token", true);

        public Task<IReadOnlyList<TicketConnection>> ListAsync(
            string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TicketConnection>>(
                tenantId == "tenant-a" ? [_connection] : []);

        public Task AddAsync(
            TicketConnection connection, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryLinkRepository : ITicketLinkRepository
    {
        public List<TicketLink> Items { get; } = [];

        public Task<TicketLink?> FindAsync(
            string tenantId, Guid findingId, TicketProvider provider,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.FirstOrDefault(item =>
                item.TenantId == tenantId && item.FindingId == findingId && item.Provider == provider));

        public Task AddAsync(TicketLink link, CancellationToken cancellationToken = default)
        {
            Items.Add(link);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeConnector : ITicketConnector
    {
        public int Calls { get; private set; }

        public int Failures { get; set; }

        public Task<TicketResult> CreateAsync(
            TicketConnection connection, string token, TicketRequest request,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            if (Calls <= Failures)
            {
                throw new TicketConnectorException("transient");
            }

            Assert.Contains("app.lab.example:443", request.Description, StringComparison.Ordinal);
            return Task.FromResult(new TicketResult($"SEC-{Calls}", "https://jira.test/browse/SEC"));
        }
    }

    private sealed class FakeTokenSource : ITicketTokenSource
    {
        public bool Fail { get; set; }

        public Task<string> GetAsync(
            AuthenticatedUser user, string tenantId, string secretName, string correlationId,
            CancellationToken cancellationToken = default) =>
            Fail
                ? throw new InvalidOperationException("secret unavailable")
                : Task.FromResult("token");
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