using Microsoft.EntityFrameworkCore;

using Trex.Domain.Graph;
using Trex.Infrastructure.Graph;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class GraphRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Graph_round_trips_assets_edges_nodes_and_anchors()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfGraphRepository(context);

        var host = Asset.Create("tenant-a", engagementId, AssetType.Host, "app.lab.example", "dns", "scan", Now);
        var ip = Asset.Create("tenant-a", engagementId, AssetType.IpAddress, "10.0.0.5", "dns", "scan", Now);
        var edge = AssetEdge.Create(
            "tenant-a", engagementId, host.Id, ip.Id, AssetRelationship.ResolvesTo, "dns");
        var goal = ExplorationNode.Create(
            "tenant-a", engagementId, ExplorationNodeType.Goal, "goal-1", "Check app",
            ExplorationCoverage.InProgress, "planner", Now);
        var anchor = ExplorationAnchor.Create(
            "tenant-a", engagementId, goal.Id, host.Id, "evidence-1", "planner");

        await repository.AddAssetAsync(host);
        await repository.AddAssetAsync(ip);
        await repository.AddAssetEdgeAsync(edge);
        await repository.UpsertNodeAsync(goal);
        await repository.AddAnchorAsync(anchor);

        var snapshot = await repository.GetSnapshotAsync("tenant-a", engagementId);

        Assert.Equal(2, snapshot.Assets.Count);
        Assert.Single(snapshot.AssetEdges);
        Assert.Single(snapshot.Nodes);
        Assert.Single(snapshot.Anchors);
        Assert.Equal("evidence-1", snapshot.Anchors[0].EvidenceReference);
        Assert.Empty((await repository.GetSnapshotAsync("tenant-b", engagementId)).Assets);
    }

    [Fact]
    public async Task Repeated_asset_is_deduplicated_by_deterministic_id()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfGraphRepository(context);
        var first = Asset.Create("tenant-a", engagementId, AssetType.Host, "app.lab.example", "dns", null, Now);
        var second = Asset.Create("tenant-a", engagementId, AssetType.Host, "APP.LAB.EXAMPLE", "http", null, Now);

        await repository.AddAssetAsync(first);
        await repository.AddAssetAsync(second);

        var snapshot = await repository.GetSnapshotAsync("tenant-a", engagementId);
        Assert.Single(snapshot.Assets);
        Assert.Equal("dns", snapshot.Assets[0].Source);
    }

    [Fact]
    public async Task Conflicting_node_observations_merge_fail_closed()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfGraphRepository(context);
        var explored = ExplorationNode.Create(
            "tenant-a", engagementId, ExplorationNodeType.Goal, "goal-1", "Check app",
            ExplorationCoverage.Explored, "worker", Now);
        var denied = ExplorationNode.Create(
            "tenant-a", engagementId, ExplorationNodeType.Goal, "goal-1", "Check app",
            ExplorationCoverage.Denied, "policy", Now.AddMinutes(1));

        await repository.UpsertNodeAsync(explored);
        await repository.UpsertNodeAsync(denied);

        var snapshot = await repository.GetSnapshotAsync("tenant-a", engagementId);
        Assert.Equal(ExplorationCoverage.Denied, Assert.Single(snapshot.Nodes).Coverage);
    }

    [Fact]
    public async Task Repeated_edges_and_anchors_are_idempotent()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfGraphRepository(context);
        var first = Asset.Create("tenant-a", engagementId, AssetType.Host, "app.lab.example", "dns", null, Now);
        var second = Asset.Create("tenant-a", engagementId, AssetType.IpAddress, "10.0.0.5", "dns", null, Now);
        await repository.AddAssetAsync(first);
        await repository.AddAssetAsync(second);
        var edge = AssetEdge.Create(
            "tenant-a", engagementId, first.Id, second.Id, AssetRelationship.ResolvesTo, null);
        await repository.AddAssetEdgeAsync(edge);
        await repository.AddAssetEdgeAsync(edge);

        var node = ExplorationNode.Create(
            "tenant-a", engagementId, ExplorationNodeType.Goal, "goal-1", "Check", ExplorationCoverage.Explored, null, Now);
        await repository.UpsertNodeAsync(node);
        var anchor = ExplorationAnchor.Create(
            "tenant-a", engagementId, node.Id, first.Id, "evidence", "worker");
        await repository.AddAnchorAsync(anchor);
        await repository.AddAnchorAsync(anchor);

        var snapshot = await repository.GetSnapshotAsync("tenant-a", engagementId);
        Assert.Single(snapshot.AssetEdges);
        Assert.Single(snapshot.Anchors);
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}