using Trex.Domain.Graph;

namespace Trex.Application.Graph;

/// <summary>
/// Deterministic graph layouts. The DAG layout tolerates cycles and orphans by capping
/// depth relaxation; the force layout uses a fixed initial circle and a fixed iteration
/// count so the same snapshot always renders the same coordinates.
/// </summary>
public static class GraphLayout
{
    public sealed record Position(double X, double Y);

    public sealed record DagResult(
        IReadOnlyDictionary<Guid, Position> Positions,
        IReadOnlyDictionary<Guid, int> Depths);

    public static DagResult ComputeDag(
        IReadOnlyList<GraphNodeView> nodes,
        IReadOnlyList<GraphNodeEdgeView> edges,
        double horizontalSpacing = 220,
        double verticalSpacing = 120)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(edges);

        var ids = nodes.Select(node => node.Id).ToHashSet();
        var parents = nodes.ToDictionary(
            node => node.Id,
            _ => new List<Guid>());
        foreach (var edge in edges)
        {
            if (ids.Contains(edge.FromNodeId) && ids.Contains(edge.ToNodeId))
            {
                parents[edge.ToNodeId].Add(edge.FromNodeId);
            }
        }

        var depths = nodes.ToDictionary(node => node.Id, _ => 0);
        // Relax depth by longest parent path. Capping at node count means a cycle settles
        // instead of growing forever; orphan/root nodes keep depth 0.
        for (var iteration = 0; iteration < nodes.Count; iteration++)
        {
            var changed = false;
            foreach (var node in nodes)
            {
                foreach (var parent in parents[node.Id])
                {
                    var candidate = Math.Min(nodes.Count, depths[parent] + 1);
                    if (candidate > depths[node.Id])
                    {
                        depths[node.Id] = candidate;
                        changed = true;
                    }
                }
            }

            if (!changed)
            {
                break;
            }
        }

        var positions = new Dictionary<Guid, Position>();
        foreach (var group in nodes
            .GroupBy(node => depths[node.Id])
            .OrderBy(group => group.Key))
        {
            var index = 0;
            foreach (var node in group.OrderBy(node => node.Label, StringComparer.Ordinal))
            {
                positions[node.Id] = new Position(
                    group.Key * horizontalSpacing,
                    index * verticalSpacing);
                index++;
            }
        }

        return new DagResult(positions, depths);
    }

    public static IReadOnlyDictionary<Guid, Position> ComputeForce(
        IReadOnlyList<Guid> ids,
        IReadOnlyList<(Guid From, Guid To)> edges,
        double radius = 380,
        int iterations = 140)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(edges);

        var ordered = ids.Distinct().OrderBy(id => id).ToArray();
        if (ordered.Length == 0)
        {
            return new Dictionary<Guid, Position>();
        }

        var positions = new Dictionary<Guid, (double X, double Y)>();
        for (var index = 0; index < ordered.Length; index++)
        {
            var angle = 2 * Math.PI * index / ordered.Length;
            positions[ordered[index]] = (
                Math.Cos(angle) * radius,
                Math.Sin(angle) * radius);
        }

        var idSet = ordered.ToHashSet();
        var links = edges
            .Where(edge => idSet.Contains(edge.From) && idSet.Contains(edge.To))
            .ToArray();
        var area = radius * radius;
        var k = Math.Sqrt(area / ordered.Length);

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var forces = ordered.ToDictionary(id => id, _ => (X: 0d, Y: 0d));
            for (var i = 0; i < ordered.Length; i++)
            {
                for (var j = i + 1; j < ordered.Length; j++)
                {
                    var a = positions[ordered[i]];
                    var b = positions[ordered[j]];
                    var dx = a.X - b.X;
                    var dy = a.Y - b.Y;
                    var distance = Math.Max(0.1, Math.Sqrt((dx * dx) + (dy * dy)));
                    var repulsion = (k * k) / distance;
                    var ux = dx / distance;
                    var uy = dy / distance;
                    forces[ordered[i]] = (forces[ordered[i]].X + (ux * repulsion), forces[ordered[i]].Y + (uy * repulsion));
                    forces[ordered[j]] = (forces[ordered[j]].X - (ux * repulsion), forces[ordered[j]].Y - (uy * repulsion));
                }
            }

            foreach (var (from, to) in links)
            {
                var a = positions[from];
                var b = positions[to];
                var dx = a.X - b.X;
                var dy = a.Y - b.Y;
                var distance = Math.Max(0.1, Math.Sqrt((dx * dx) + (dy * dy)));
                var attraction = (distance * distance) / k;
                var ux = dx / distance;
                var uy = dy / distance;
                forces[from] = (forces[from].X - (ux * attraction), forces[from].Y - (uy * attraction));
                forces[to] = (forces[to].X + (ux * attraction), forces[to].Y + (uy * attraction));
            }

            const double temperature = 12;
            foreach (var id in ordered)
            {
                var (x, y) = positions[id];
                var force = forces[id];
                var magnitude = Math.Max(0.1, Math.Sqrt((force.X * force.X) + (force.Y * force.Y)));
                var step = Math.Min(temperature, magnitude);
                positions[id] = (
                    x + (force.X / magnitude * step),
                    y + (force.Y / magnitude * step));
            }
        }

        return positions.ToDictionary(
            pair => pair.Key,
            pair => new Position(pair.Value.X, pair.Value.Y));
    }
}

public sealed record CoverageSummary(
    int Total,
    int Tested,
    int Untested,
    int OutOfScope,
    int Denied,
    int Unknown)
{
    public static CoverageSummary From(CoverageReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new CoverageSummary(
            report.Assets.Count,
            report.Assets.Count(item => item.Status == ExplorationCoverage.Explored),
            report.Assets.Count(item => item.Status is ExplorationCoverage.Unexplored
                or ExplorationCoverage.InProgress),
            0,
            report.Assets.Count(item => item.Status == ExplorationCoverage.Denied),
            report.Assets.Count(item => item.Status == ExplorationCoverage.Unknown));
    }
}