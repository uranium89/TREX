using Trex.Application.Graph;
using Trex.Domain.Graph;

namespace Trex.AgentRuntime.Tests.Graph;

public sealed class GraphLayoutTests
{
    [Fact]
    public void Dag_layout_is_deterministic_and_survives_cycles_and_orphans()
    {
        var now = DateTimeOffset.UtcNow;
        var a = Node("A", now);
        var b = Node("B", now);
        var c = Node("C", now);
        var orphan = Node("Orphan", now);
        var nodes = new[] { a, b, c, orphan };
        var edges = new[]
        {
            Edge(a.Id, b.Id),
            Edge(b.Id, c.Id),
            Edge(c.Id, b.Id)
        };

        var first = GraphLayout.ComputeDag(nodes, edges);
        var second = GraphLayout.ComputeDag(nodes, edges);

        Assert.Equal(nodes.Length, first.Positions.Count);
        Assert.All(first.Positions.Values, position =>
        {
            Assert.True(double.IsFinite(position.X));
            Assert.True(double.IsFinite(position.Y));
        });
        Assert.Equal(first.Depths, second.Depths);
        Assert.Equal(
            first.Positions.OrderBy(pair => pair.Key).Select(pair => pair.Value),
            second.Positions.OrderBy(pair => pair.Key).Select(pair => pair.Value));
        Assert.Equal(0, first.Depths[orphan.Id]);
        Assert.True(first.Positions.Values.Select(value => value.Y).Distinct().Count() > 1);
    }

    [Fact]
    public void Force_layout_is_deterministic_and_finite()
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var edges = new[] { (ids[0], ids[1]), (ids[1], ids[2]), (ids[2], ids[3]) };

        var first = GraphLayout.ComputeForce(ids, edges, iterations: 30);
        var second = GraphLayout.ComputeForce(ids, edges, iterations: 30);

        Assert.Equal(ids.Length, first.Count);
        Assert.All(first.Values, position =>
        {
            Assert.True(double.IsFinite(position.X));
            Assert.True(double.IsFinite(position.Y));
        });
        Assert.Equal(
            first.OrderBy(pair => pair.Key).Select(pair => pair.Value),
            second.OrderBy(pair => pair.Key).Select(pair => pair.Value));
    }

    [Fact]
    public void Coverage_summary_counts_statuses()
    {
        var report = new CoverageReport(
            [],
            [
                new CoverageItem(Guid.NewGuid(), "tested", ExplorationCoverage.Explored),
                new CoverageItem(Guid.NewGuid(), "pending", ExplorationCoverage.Unexplored),
                new CoverageItem(Guid.NewGuid(), "in progress", ExplorationCoverage.InProgress),
                new CoverageItem(Guid.NewGuid(), "denied", ExplorationCoverage.Denied),
                new CoverageItem(Guid.NewGuid(), "unknown", ExplorationCoverage.Unknown)
            ],
            false,
            "partial");

        var summary = CoverageSummary.From(report);

        Assert.Equal(5, summary.Total);
        Assert.Equal(1, summary.Tested);
        Assert.Equal(2, summary.Untested);
        Assert.Equal(1, summary.Denied);
        Assert.Equal(1, summary.Unknown);
        Assert.Equal(0, summary.OutOfScope);
    }

    private static GraphNodeView Node(string label, DateTimeOffset now) =>
        new(Guid.NewGuid(), ExplorationNodeType.Goal, label, label,
            ExplorationCoverage.Unexplored, null, now, now);

    private static GraphNodeEdgeView Edge(Guid from, Guid to) =>
        new(Guid.NewGuid(), from, to, ExplorationEdgeType.DependsOn, null);
}