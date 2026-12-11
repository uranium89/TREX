using Trex.Domain.Graph;

namespace Trex.AgentRuntime.Tests.Graph;

public sealed class GraphModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid EngagementId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void Asset_ids_are_deterministic_and_type_scoped()
    {
        var first = Asset.Create("tenant-a", EngagementId, AssetType.Host, "APP.Lab.Example.", "dns", null, Now);
        var second = Asset.Create("tenant-a", EngagementId, AssetType.Host, "app.lab.example", "http", "seen", Now.AddMinutes(1));
        var ip = Asset.Create("tenant-a", EngagementId, AssetType.IpAddress, "10.0.0.5", "dns", null, Now);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("app.lab.example", first.Value);
        Assert.NotEqual(first.Id, ip.Id);
        Assert.Equal("10.0.0.5", ip.Value);
    }

    [Fact]
    public void Asset_ids_are_tenant_and_engagement_scoped()
    {
        var first = Asset.Create("tenant-a", EngagementId, AssetType.Host, "app.lab.example", "dns", null, Now);
        var second = Asset.Create("tenant-b", EngagementId, AssetType.Host, "app.lab.example", "dns", null, Now);
        var third = Asset.Create("tenant-a", Guid.NewGuid(), AssetType.Host, "app.lab.example", "dns", null, Now);

        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(first.Id, third.Id);
    }

    [Theory]
    [InlineData(AssetType.Host, "*.example.com")]
    [InlineData(AssetType.Host, "10.0.0.5")]
    [InlineData(AssetType.IpAddress, "not-an-ip")]
    [InlineData(AssetType.Port, "70000")]
    [InlineData(AssetType.Service, "two words")]
    public void Invalid_asset_values_are_rejected(AssetType type, string value)
    {
        Assert.Throws<ArgumentException>(
            () => Asset.Create("tenant-a", EngagementId, type, value, "test", null, Now));
    }

    [Fact]
    public void Endpoint_assets_drop_query_and_fragment_and_reject_credentials()
    {
        var endpoint = Asset.Create(
            "tenant-a",
            EngagementId,
            AssetType.Endpoint,
            "https://app.lab.example/login?token=secret#section",
            "http",
            null,
            Now);

        Assert.Equal("https://app.lab.example/login", endpoint.Value);
        Assert.Throws<ArgumentException>(
            () => Asset.Create(
                "tenant-a",
                EngagementId,
                AssetType.Endpoint,
                "https://user:secret@app.lab.example/",
                "http",
                null,
                Now));
    }

    [Fact]
    public void Edges_are_deterministic_and_reject_self_reference()
    {
        var first = Asset.Create("tenant-a", EngagementId, AssetType.Host, "app.lab.example", "dns", null, Now);
        var second = Asset.Create("tenant-a", EngagementId, AssetType.IpAddress, "10.0.0.5", "dns", null, Now);

        var edge1 = AssetEdge.Create("tenant-a", EngagementId, first.Id, second.Id, AssetRelationship.ResolvesTo, "dns");
        var edge2 = AssetEdge.Create("tenant-a", EngagementId, first.Id, second.Id, AssetRelationship.ResolvesTo, "dns-2");

        Assert.Equal(edge1.Id, edge2.Id);
        Assert.Throws<ArgumentException>(
            () => AssetEdge.Create("tenant-a", EngagementId, first.Id, first.Id, AssetRelationship.References, null));
    }

    [Fact]
    public void Coverage_merge_is_fail_closed_for_denied_and_unknown()
    {
        Assert.Equal(
            ExplorationCoverage.Denied,
            ExplorationNode.MergeCoverage(ExplorationCoverage.Explored, ExplorationCoverage.Denied));
        Assert.Equal(
            ExplorationCoverage.Unknown,
            ExplorationNode.MergeCoverage(ExplorationCoverage.Explored, ExplorationCoverage.Unknown));
        Assert.Equal(
            ExplorationCoverage.Explored,
            ExplorationNode.MergeCoverage(ExplorationCoverage.Explored, ExplorationCoverage.Explored));
        Assert.Equal(
            ExplorationCoverage.InProgress,
            ExplorationNode.MergeCoverage(ExplorationCoverage.Unexplored, ExplorationCoverage.InProgress));
    }

    [Fact]
    public void Node_ids_are_deterministic_and_merge_preserves_creation_time()
    {
        var first = ExplorationNode.Create(
            "tenant-a", EngagementId, ExplorationNodeType.Goal, "goal-1", "Find exposed admin",
            ExplorationCoverage.InProgress, "planner", Now);
        var second = ExplorationNode.Create(
            "tenant-a", EngagementId, ExplorationNodeType.Goal, "goal-1", "Find exposed admin",
            ExplorationCoverage.Denied, "policy", Now.AddMinutes(1));

        var merged = first.Merge(second.Coverage, second.Provenance, Now.AddMinutes(2));

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(ExplorationCoverage.Denied, merged.Coverage);
        Assert.Equal(first.CreatedAtUtc, merged.CreatedAtUtc);
    }
}