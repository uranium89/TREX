using System.Net;
using System.Text.Json;

using Trex.Application.Agent;
using Trex.Application.Audit;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Findings;
using Trex.Application.Governance;
using Trex.Application.Graph;
using Trex.Application.Scope;
using Trex.Application.Time;
using Trex.Application.Tools;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Evidence;
using Trex.Domain.Governance;
using Trex.Domain.Graph;
using Trex.Domain.Scope;

namespace Trex.Infrastructure.Tests.Agent;

public sealed class WebAssessmentResultIngestorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid EvidenceId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly ActorContext Actor = new("operator-1", AuditActorCategory.Human);

    [Fact]
    public async Task Malformed_output_is_rejected_without_persisting()
    {
        var harness = CreateHarness();

        var summary = await harness.IngestAsync("web.http_inspect", "not-json");

        Assert.False(summary.Accepted);
        Assert.Empty(harness.Traffic.Flows);
        Assert.Empty(harness.Graph.Assets);
        Assert.Empty(harness.Findings.Findings);
    }

    [Fact]
    public async Task Oversized_output_is_rejected()
    {
        var harness = CreateHarness();
        var oversized = new string('x', WebAssessmentResultIngestor.MaxOutputBytes + 1);

        var summary = await harness.IngestAsync("web.http_inspect", oversized);

        Assert.False(summary.Accepted);
        Assert.Empty(harness.Traffic.Flows);
    }

    [Fact]
    public async Task Non_web_tool_output_is_ignored()
    {
        var harness = CreateHarness();

        var summary = await harness.IngestAsync("mcp.some_tool", Payload());

        Assert.False(summary.Accepted);
        Assert.Empty(harness.Traffic.Flows);
    }

    [Fact]
    public async Task Flows_are_redacted_bounded_and_linked_to_evidence()
    {
        var harness = CreateHarness();

        var summary = await harness.IngestAsync("web.http_inspect", Payload());

        Assert.True(summary.Accepted, summary.RejectionReason);
        var flow = Assert.Single(harness.Traffic.Flows);
        Assert.Equal("web-scanner", flow.Source);
        Assert.Equal("target.test", flow.Host);
        Assert.Equal(EvidenceId, flow.EvidenceId);
        Assert.Contains("[REDACTED]", flow.RedactedRequestHeaders, StringComparison.Ordinal);
        Assert.DoesNotContain("bearer-secret", flow.RedactedRequestHeaders, StringComparison.Ordinal);
        Assert.DoesNotContain("session-secret", flow.RedactedResponseHeaders, StringComparison.Ordinal);
        Assert.True(flow.RedactedResponseBodyPreview.Length <= WebAssessmentResultIngestor.PreviewLength);
    }

    [Fact]
    public async Task Out_of_scope_flow_is_skipped()
    {
        var harness = CreateHarness();

        var summary = await harness.IngestAsync(
            "web.http_inspect",
            Payload(host: "outside.test"));

        Assert.True(summary.Accepted);
        Assert.Equal(1, summary.DeniedHosts);
        Assert.Empty(harness.Traffic.Flows);
    }

    [Fact]
    public async Task Discovered_endpoints_create_assets_and_edges()
    {
        var harness = CreateHarness();

        var summary = await harness.IngestAsync(
            "web.crawl_links",
            Payload(
                endpoints: """[{"url":"http://target.test:8080/about","method":"GET","sourceTag":"href"}]"""));

        Assert.Equal(1, summary.EndpointsAdded);
        Assert.Contains(harness.Graph.Assets, asset => asset.Type == AssetType.Host);
        Assert.Contains(
            harness.Graph.Assets,
            asset => asset.Type == AssetType.Endpoint
                && asset.Value == "http://target.test:8080/about");
        Assert.Single(harness.Graph.Edges);
    }

    [Fact]
    public async Task Flow_url_must_match_the_scope_checked_host_and_port()
    {
        var harness = CreateHarness();
        var payload = Payload().Replace(
            "http://target.test:8080/", "http://other.test:9999/", StringComparison.Ordinal);

        var summary = await harness.IngestAsync("web.http_inspect", payload);

        Assert.True(summary.Accepted, summary.RejectionReason);
        Assert.Empty(harness.Traffic.Flows);
    }

    [Fact]
    public async Task Candidate_findings_outside_scope_are_dropped()
    {
        var harness = CreateHarness();
        var candidate = """
            {"title":"Out of scope","severity":"medium","affectedHost":"other.test",
             "affectedPort":8080,"description":"No CSP.","evidenceQuote":"HTTP/1.1 200 OK"}
            """;

        var summary = await harness.IngestAsync(
            "web.http_inspect",
            Payload(findings: $"[{candidate}]"));

        Assert.Equal(0, summary.FindingsProposed);
        Assert.Equal(1, summary.DeniedHosts);
        Assert.Empty(harness.Findings.Findings);
    }

    [Fact]
    public async Task Candidate_findings_are_proposed_and_deduplicated()
    {
        var harness = CreateHarness();
        var candidate = """
            {"title":"Missing CSP","severity":"medium","affectedHost":"target.test",
             "affectedPort":8080,"description":"No CSP.","evidenceQuote":"HTTP/1.1 200 OK"}
            """;

        var summary = await harness.IngestAsync(
            "web.http_inspect",
            Payload(findings: $"[{candidate},{candidate}]"));

        Assert.Equal(1, summary.FindingsProposed);
        Assert.Equal(1, summary.DuplicateFindings);
        var finding = Assert.Single(harness.Findings.Findings);
        Assert.Equal(Trex.Domain.Findings.FindingStatus.Proposed, finding.Status);
        Assert.Equal(Trex.Domain.Findings.FindingSourceKind.ToolObservation, finding.SourceKind);
    }

    private static Harness CreateHarness()
    {
        var clock = new FixedClock();
        var audit = new AuditService(new RecordingAuditLog(), clock);
        var roeRepository = new StubRoeRepository(ApprovedRoe());
        var traffic = new FakeTrafficFlowRepository();
        var graph = new FakeGraphRepository();
        var findingRepository = new FakeFindingRepository();
        var findingService = new FindingService(
            findingRepository, new UnusedEvidenceReader(), audit, clock);
        var scope = new ScopeEvaluator(
            roeRepository,
            new StubScopeResolver(),
            audit,
            clock,
            new ScopeEvaluationOptions());
        var ingestor = new WebAssessmentResultIngestor(
            traffic, graph, findingService, scope, clock);
        return new Harness(ingestor, traffic, graph, findingRepository);
    }

    private static RulesOfEngagement ApprovedRoe()
    {
        var roe = RulesOfEngagement.CreateDraft(
            "tenant-a",
            EngagementId,
            1,
            null,
            "Example Customer Security",
            new string('a', 64),
            "signature-id=test",
            Now.AddHours(-1),
            Now.AddHours(2),
            "UTC",
            [ScopeRule.Create(ScopeListKind.Allow, "target.test", PortRange.Create(8080, 8080))],
            [],
            [ActionClass.Passive, ActionClass.ActiveRead],
            [RateLimit.Create("web-requests", 60, TimeSpan.FromSeconds(60))],
            "creator",
            Now);
        roe.Approve("reviewer", AuditActorCategory.Human, Now, "corr-approve");
        return roe;
    }

    private static string Payload(
        string host = "target.test",
        string? endpoints = null,
        string? findings = null) => $$"""
        {
          "flows": [
            {
              "method": "GET",
              "url": "http://{{host}}:8080/",
              "host": "{{host}}",
              "port": 8080,
              "statusLine": "HTTP/1.1 200 OK",
              "statusCode": 200,
              "contentType": "text/html",
              "responseSizeBytes": 120,
              "requestHeaders": { "Authorization": "Bearer bearer-secret", "Accept": "text/html" },
              "responseHeaders": {
                "Set-Cookie": "session=session-secret; Path=/",
                "Content-Type": "text/html"
              },
              "responseBodyExcerpt": "<html>token=abc123</html>"
            }
          ],
          "observations": [],
          "candidateFindings": {{findings ?? "[]"}},
          "discoveredEndpoints": {{endpoints ?? "[]"}}
        }
        """;

    private sealed record Harness(
        WebAssessmentResultIngestor Ingestor,
        FakeTrafficFlowRepository Traffic,
        FakeGraphRepository Graph,
        FakeFindingRepository Findings)
    {
        public Task<WebAssessmentIngestSummary> IngestAsync(string toolName, string output) =>
            Ingestor.IngestAsync(
                "tenant-a",
                EngagementId,
                toolName,
                new ToolExecutionResult(false, output, [EvidenceId.ToString("D")]),
                Actor,
                "corr-1");
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class RecordingAuditLog : IAuditLog
    {
        private readonly List<AuditEntryDraft> _drafts = [];

        public Task<AuditEntry> AppendAsync(
            AuditEntryDraft draft,
            CancellationToken cancellationToken = default)
        {
            _drafts.Add(draft);
            return Task.FromResult(
                AuditEntry.Create(
                    draft.TenantId,
                    _drafts.Count,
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

    private sealed class StubRoeRepository(RulesOfEngagement roe) : IRoeRepository
    {
        public Task<RulesOfEngagement?> FindAsync(
            string tenantId, Guid engagementId, int version, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe.Version == version ? roe : null);

        public Task<RulesOfEngagement?> FindLatestAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe);

        public Task<RulesOfEngagement?> FindCurrentApprovedAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<RulesOfEngagement?>(roe);

        public Task<IReadOnlyList<RulesOfEngagement>> ListAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RulesOfEngagement>>([roe]);

        public Task AddAsync(RulesOfEngagement item, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task SaveAsync(
            RulesOfEngagement item, long expectedRevision, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubScopeResolver : IScopeResolver
    {
        public Task<IReadOnlyList<IPAddress>> ResolveAsync(
            string host,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<IPAddress>>([IPAddress.Parse("93.184.216.34")]);
    }

    private sealed class UnusedEvidenceReader : IEvidenceReader
    {
        public Task<EvidenceContent> ReadAsync(
            string tenantId,
            Guid engagementId,
            Guid evidenceId,
            EvidenceDirection direction,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeTrafficFlowRepository : ITrafficFlowRepository
    {
        public List<RecordedHttpFlow> Flows { get; } = [];

        public Task AddRangeAsync(
            IReadOnlyList<RecordedHttpFlow> flows,
            CancellationToken cancellationToken = default)
        {
            Flows.AddRange(flows);
            return Task.CompletedTask;
        }

        public Task<TrafficFlowPage> SearchAsync(
            string tenantId, TrafficFlowQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrafficFlowPage(Flows, Flows.Count, 1, 50));

        public Task<RecordedHttpFlow?> FindAsync(
            string tenantId, Guid flowId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Flows.FirstOrDefault(flow => flow.Id == flowId));

        public Task SaveAsync(RecordedHttpFlow flow, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<int> DeleteByHostAsync(
            string tenantId, string host, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<int> PurgeAsync(string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task<long> CountAsync(string tenantId, CancellationToken cancellationToken = default) =>
            Task.FromResult((long)Flows.Count);

        public Task<IReadOnlyList<RecordedHttpFlow>> ListAsync(
            string tenantId, IReadOnlyList<Guid> flowIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RecordedHttpFlow>>(
                Flows.Where(flow => flowIds.Contains(flow.Id)).ToArray());

        public Task<IReadOnlyList<Guid>> ListEngagementIdsAsync(
            string tenantId, string? host, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>(
                Flows.Where(flow => host is null || flow.Host == host)
                    .Select(flow => flow.EngagementId)
                    .Distinct()
                    .ToArray());
    }

    private sealed class FakeGraphRepository : IGraphRepository
    {
        public List<Asset> Assets { get; } = [];

        public List<AssetEdge> Edges { get; } = [];

        public List<ExplorationNode> Nodes { get; } = [];

        public Task<Asset> AddAssetAsync(Asset asset, CancellationToken cancellationToken = default)
        {
            if (!Assets.Any(existing => existing.Id == asset.Id))
            {
                Assets.Add(asset);
            }

            return Task.FromResult(asset);
        }

        public Task<AssetEdge> AddAssetEdgeAsync(
            AssetEdge edge, CancellationToken cancellationToken = default)
        {
            Edges.Add(edge);
            return Task.FromResult(edge);
        }

        public Task<ExplorationNode> UpsertNodeAsync(
            ExplorationNode node, CancellationToken cancellationToken = default)
        {
            Nodes.RemoveAll(existing => existing.Id == node.Id);
            Nodes.Add(node);
            return Task.FromResult(node);
        }

        public Task<ExplorationEdge> AddExplorationEdgeAsync(
            ExplorationEdge edge, CancellationToken cancellationToken = default) =>
            Task.FromResult(edge);

        public Task<ExplorationAnchor> AddAnchorAsync(
            ExplorationAnchor anchor, CancellationToken cancellationToken = default) =>
            Task.FromResult(anchor);

        public Task<GraphSnapshot> GetSnapshotAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GraphSnapshot(Assets, Edges, Nodes, [], []));
    }

    private sealed class FakeFindingRepository : IFindingRepository
    {
        public List<Trex.Domain.Findings.Finding> Findings { get; } = [];

        public Task AddAsync(
            Trex.Domain.Findings.Finding finding, CancellationToken cancellationToken = default)
        {
            Findings.Add(finding);
            return Task.CompletedTask;
        }

        public Task<Trex.Domain.Findings.Finding?> FindAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Findings.FirstOrDefault(finding => finding.Id == findingId));

        public Task SaveAsync(
            Trex.Domain.Findings.Finding finding,
            long expectedRevision,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task AddTransitionAsync(
            Trex.Domain.Findings.FindingTransition transition,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<Trex.Domain.Findings.Finding>> ListForEngagementAsync(
            string tenantId, Guid engagementId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Trex.Domain.Findings.Finding>>(
                Findings.Where(finding => finding.EngagementId == engagementId).ToArray());

        public Task<IReadOnlyList<Trex.Domain.Findings.FindingTransition>> ListTransitionsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Trex.Domain.Findings.FindingTransition>>([]);

        public Task AddRetestAsync(
            Trex.Domain.Findings.FindingRetest retest,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<Trex.Domain.Findings.FindingRetest>> ListRetestsAsync(
            string tenantId, Guid findingId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Trex.Domain.Findings.FindingRetest>>([]);
    }
}