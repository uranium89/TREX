namespace Trex.LoadRunner;

/// <summary>Thread-safe latency/error accumulator for one operation type.</summary>
public sealed class OperationMetrics(string name)
{
    private readonly object _gate = new();
    private readonly List<double> _latencies = [];
    private int _errors;

    public string Name { get; } = name;

    public void Record(double elapsedMs, bool success)
    {
        lock (_gate)
        {
            _latencies.Add(elapsedMs);
            if (!success)
            {
                _errors++;
            }
        }
    }

    public MetricSnapshot Snapshot()
    {
        double[] samples;
        int errors;
        lock (_gate)
        {
            samples = [.. _latencies];
            errors = _errors;
        }

        Array.Sort(samples);
        var count = samples.Length;
        return new MetricSnapshot(
            Name,
            count,
            errors,
            count == 0 ? 0 : (double)errors / count,
            count == 0 ? 0 : Percentile(samples, 50),
            count == 0 ? 0 : Percentile(samples, 95),
            count == 0 ? 0 : Percentile(samples, 99),
            count == 0 ? 0 : samples[^1]);
    }

    private static double Percentile(double[] sorted, double percentile)
    {
        if (sorted.Length == 0)
        {
            return 0;
        }

        var rank = (int)Math.Ceiling(percentile / 100d * sorted.Length) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
    }
}

public sealed record MetricSnapshot(
    string Name,
    int Count,
    int Errors,
    double ErrorRate,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs);

public sealed record ScenarioResult(
    string Name,
    bool Passed,
    IReadOnlyList<string> Failures,
    IReadOnlyList<MetricSnapshot> Metrics,
    IReadOnlyDictionary<string, double> Measurements,
    IReadOnlyDictionary<string, string> Details);

public sealed record ResourceSample(
    double ElapsedSeconds,
    double WorkingSetMb,
    double ManagedMemoryMb,
    int Threads,
    int DatabaseConnections);

public sealed record LoadRunReport(
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    string Machine,
    RunnerOptions Options,
    IReadOnlyList<ScenarioResult> Scenarios,
    IReadOnlyList<ResourceSample> Resources)
{
    public bool Passed => Scenarios.All(scenario => scenario.Passed);
}