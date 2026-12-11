using Trex.Application.Graph;
using Trex.Domain.Graph;

namespace Trex.AgentRuntime.Tests.Graph;

public sealed class GraphServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public async Task Coverage_distinguishes_explored_unexplored_denied_and_unknown()
    {
        var repository = new FakeGraphRepository();
        var service = new GraphService(repository);
        var tested = NewAsset("app.lab.example");
        var untested = NewAsset("api.lab.example");
        var denied = NewAsset("admin.lab.example");
        var unknown = NewAsset("vpn.lab.example");
        foreach (var asset in new[] { tested, untested, denied, unknown })
        {
            await service.AddAssetAsync(asset);
        }

        var testedNode = Node("tested", ExplorationCoverage.Explored);
        var deniedNode = Node("denied", ExplorationCoverage.Denied);
        var unknownNode = Node("unknown", ExplorationCoverage.Unknown);
        foreach (var node in new[] { testedNode, deniedNode, unknownNode })
        {
            await service.UpsertNodeAsync(node);
        }

        await service.AddAnchorAsync(Anchor(testedNode, tested));
        await service.AddAnchorAsync(Anchor(deniedNode, denied));
        await service.AddAnchorAsync(Anchor(unknownNode, unknown));

        var coverage = await service.GetCoverageAsync("tenant-a", EngagementId);

        Assert.False(coverage.IsComplete);
        Assert.Contains("not proof", coverage.Notes, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ExplorationCoverage.Explored, coverage.Assets.Single(item => item.Id == tested.Id).Status);
        Assert.Equal(ExplorationCoverage.Unexplored, coverage.Assets.Single(item => item.Id == untested.Id).Status);
        Assert.Equal(ExplorationCoverage.Denied, coverage.Assets.Single(item => item.Id == denied.Id).Status);
        Assert.Equal(ExplorationCoverage.Unknown, coverage.Assets.Single(item => item.Id == unknown.Id).Status);
    }

    [Fact]
    public async Task Repeated_asset_observation_is_deduplicated()
    {
        var repository = new FakeGraphRepository();
        var service = new GraphService(repository);
        var first = NewAsset("app.lab.example");
        var second = NewAsset("APP.LAB.EXAMPLE");

        await service.AddAssetAsync(first);
        await service.AddAssetAsync(second);

        var snapshot = await service.GetSnapshotAsync("tenant-a", EngagementId);
        Assert.Single(snapshot.Assets);
    }

    [Fact]
    public async Task Tenant_and_engagement_scoping_is_preserved()
    {
        var repository = new FakeGraphRepository();
        var service = new GraphService(repository);
        await service.AddAssetAsync(NewAsset("app.lab.example"));

        var otherTenant = await service.GetSnapshotAsync("tenant-b", EngagementId);
        var otherEngagement = await service.GetSnapshotAsync("tenant-a", Guid.NewGuid());

        Assert.Empty(otherTenant.Assets);
        Assert.Empty(otherEngagement.Assets);
    }

    [Fact]
    public async Task Conflicting_node_observations_fail_closed()
    {
        var repository = new FakeGraphRepository();
        var service = new GraphService(repository);
        await service.UpsertNodeAsync(Node("goal", ExplorationCoverage.Explored));
        await service.UpsertNodeAsync(Node("goal", ExplorationCoverage.Denied));

        var snapshot = await service.GetSnapshotAsync("tenant-a", EngagementId);

        Assert.Equal(ExplorationCoverage.Denied, Assert.Single(snapshot.Nodes).Coverage);
    }

    private static Asset NewAsset(string host) =>
        Asset.Create("tenant-a", EngagementId, AssetType.Host, host, "test", null, Now);

    private static ExplorationNode Node(string key, ExplorationCoverage coverage) =>
        ExplorationNode.Create(
            "tenant-a", EngagementId, ExplorationNodeType.Goal, key, $"Goal {key}", coverage, "test", Now);

    private static ExplorationAnchor Anchor(ExplorationNode node, Asset asset) =>
        ExplorationAnchor.Create("tenant-a", EngagementId, node.Id, asset.Id, "evidence-1", "test");

    private sealed class FakeGraphRepository : IGraphRepository
    {
        private readonly Dictionary<string, Asset> _assets = [];
        private readonly Dictionary<string, AssetEdge> _assetEdges = [];
        private readonly Dictionary<string, ExplorationNode> _nodes = [];
        private readonly Dictionary<string, ExplorationEdge> _nodeEdges = [];
        private readonly Dictionary<string, ExplorationAnchor> _anchors = [];

        public Task<Asset> AddAssetAsync(Asset asset, CancellationToken cancellationToken = default)
        {
            var key = Key(asset.TenantId, asset.EngagementId, asset.Id);
            _assets.TryAdd(key, asset);
            return Task.FromResult(_assets[key]);
        }

        public Task<AssetEdge> AddAssetEdgeAsync(AssetEdge edge, CancellationToken cancellationToken = default)
        {
            var key = Key(edge.TenantId, edge.EngagementId, edge.Id);
            _assetEdges.TryAdd(key, edge);
            return Task.FromResult(_assetEdges[key]);
        }

        public Task<ExplorationNode> UpsertNodeAsync(
            ExplorationNode node,
            CancellationToken cancellationToken = default)
        {
            var key = Key(node.TenantId, node.EngagementId, node.Id);
            if (_nodes.TryGetValue(key, out var existing))
            {
                _nodes[key] = existing.Merge(node.Coverage, node.Provenance, Now.AddMinutes(1));
            }
            else
            {
                _nodes[key] = node;
            }

            return Task.FromResult(_nodes[key]);
        }

        public Task<ExplorationEdge> AddExplorationEdgeAsync(
            ExplorationEdge edge,
            CancellationToken cancellationToken = default)
        {
            var key = Key(edge.TenantId, edge.EngagementId, edge.Id);
            _nodeEdges.TryAdd(key, edge);
            return Task.FromResult(_nodeEdges[key]);
        }

        public Task<ExplorationAnchor> AddAnchorAsync(
            ExplorationAnchor anchor,
            CancellationToken cancellationToken = default)
        {
            var key = Key(anchor.TenantId, anchor.EngagementId, anchor.Id);
            _anchors.TryAdd(key, anchor);
            return Task.FromResult(_anchors[key]);
        }

        public Task<GraphSnapshot> GetSnapshotAsync(
            string tenantId,
            Guid engagementId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GraphSnapshot(
                _assets.Values.Where(item => item.TenantId == tenantId && item.EngagementId == engagementId).ToArray(),
                _assetEdges.Values.Where(item => item.TenantId == tenantId && item.EngagementId == engagementId).ToArray(),
                _nodes.Values.Where(item => item.TenantId == tenantId && item.EngagementId == engagementId).ToArray(),
                _nodeEdges.Values.Where(item => item.TenantId == tenantId && item.EngagementId == engagementId).ToArray(),
                _anchors.Values.Where(item => item.TenantId == tenantId && item.EngagementId == engagementId).ToArray()));

        private static string Key(string tenantId, Guid engagementId, Guid id) =>
            $"{tenantId}:{engagementId:D}:{id:D}";
    }
}