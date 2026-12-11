using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Agent;
using Trex.Application.Engagements;
using Trex.Application.Evidence;
using Trex.Application.Governance;
using Trex.Application.Governance.Contracts;
using Trex.Application.Llm;
using Trex.Domain.Agent;
using Trex.Domain.Audit;
using Trex.Domain.Evidence;
using Trex.Domain.Governance;
using Trex.Infrastructure.Persistence;

namespace Trex.LoadRunner;

/// <summary>
/// Repeatable smoke/soak scenarios. They exercise only synthetic local fixtures: an in-process
/// API, a disposable PostgreSQL container, literal IP targets, and no model provider.
/// </summary>
public sealed class LoadScenarios(LoadTestHost host, RunnerOptions options)
{
    private const double MaxApiErrorRate = 0.001;

    private const double ApiReadP95Ms = 300;

    private const double ApiReadP99Ms = 750;

    private const double QueueClaimP95Ms = 250;

    private const double StopPropagationMs = 2_000;

    private const double EvidenceP95Ms = 750;

    private readonly DatasetSeeder _seeder = new(host);

    public async Task<LoadRunReport> RunAsync(CancellationToken cancellationToken = default)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var dataset = await _seeder.SeedAsync(options, cancellationToken).ConfigureAwait(false);
        var scenarios = new List<ScenarioResult>();
        await using var sampler = ResourceSampler.Start(host);

        try
        {
            scenarios.Add(await RunApiLoadAsync(dataset, cancellationToken).ConfigureAwait(false));
            scenarios.Add(await RunQueueAndControlsAsync(dataset, cancellationToken).ConfigureAwait(false));
            scenarios.Add(await RunEvidenceCaptureAsync(dataset, cancellationToken).ConfigureAwait(false));

            if (options.RunSoak)
            {
                scenarios.Add(await RunSoakAsync(dataset, cancellationToken).ConfigureAwait(false));
            }
        }
        finally
        {
            await sampler.StopAsync(cancellationToken).ConfigureAwait(false);
        }

        return new LoadRunReport(
            startedAt,
            DateTimeOffset.UtcNow,
            $"{Environment.MachineName} ({Environment.ProcessorCount} vCPU, {Environment.OSVersion})",
            options,
            scenarios,
            sampler.Samples);
    }

    private async Task<ScenarioResult> RunApiLoadAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        var metrics = new Dictionary<string, OperationMetrics>(StringComparer.Ordinal)
        {
            ["api.list"] = new("api.list"),
            ["api.detail"] = new("api.detail"),
            ["scope.allow"] = new("scope.allow"),
            ["scope.deny"] = new("scope.deny")
        };

        // Warm up routing, JIT, connection pools, and the migration path before sampling.
        for (var index = 0; index < 5; index++)
        {
            using var response = await host.OperatorClient
                .GetAsync("/api/governance/engagements", cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
        }

        await RunMixedApiWorkersAsync(
            dataset,
            options.Concurrency,
            TimeSpan.FromSeconds(options.DurationSeconds),
            metrics,
            cancellationToken).ConfigureAwait(false);

        var snapshots = metrics.Values.Select(metric => metric.Snapshot()).ToArray();
        var failures = new List<string>();
        Check(snapshots.Single(snapshot => snapshot.Name == "api.list"), ApiReadP95Ms, ApiReadP99Ms, failures);
        Check(snapshots.Single(snapshot => snapshot.Name == "api.detail"), ApiReadP95Ms, ApiReadP99Ms, failures);
        Check(snapshots.Single(snapshot => snapshot.Name == "scope.allow"), 250, 500, failures);
        Check(snapshots.Single(snapshot => snapshot.Name == "scope.deny"), 250, 500, failures);

        var total = snapshots.Sum(snapshot => snapshot.Count);
        var errors = snapshots.Sum(snapshot => snapshot.Errors);
        var errorRate = total == 0 ? 1 : (double)errors / total;
        if (errorRate > MaxApiErrorRate)
        {
            failures.Add(
                $"API error rate {errorRate:P2} exceeded {MaxApiErrorRate:P2} ({errors}/{total}).");
        }

        return new ScenarioResult(
            "api-and-authorization",
            failures.Count == 0,
            failures,
            snapshots,
            new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["requests"] = total,
                ["errors"] = errors,
                ["errorRate"] = errorRate
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["durationSeconds"] = options.DurationSeconds.ToString(CultureInfo.InvariantCulture),
                ["concurrency"] = options.Concurrency.ToString(CultureInfo.InvariantCulture),
                ["engagementId"] = dataset.RunningEngagementId.ToString("D")
            });
    }

    private async Task<ScenarioResult> RunQueueAndControlsAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        var metrics = new List<MetricSnapshot>();
        var measurements = new Dictionary<string, double>(StringComparer.Ordinal);

        await _seeder.SeedIntentsAsync(dataset.RunningEngagementId, options.QueueItems, cancellationToken)
            .ConfigureAwait(false);

        var queueMetrics = new OperationMetrics("queue.claim");
        var claimed = new ConcurrentBag<Guid>();
        var claimExceptions = 0;
        var workerCount = Math.Clamp(options.Concurrency / 2, 4, 16);
        var claimWorkers = Enumerable.Range(0, workerCount).Select(async workerIndex =>
        {
            await using var scope = host.Services.CreateAsyncScope();
            var claims = scope.ServiceProvider.GetRequiredService<IIntentClaimStore>();
            while (!cancellationToken.IsCancellationRequested)
            {
                var stopwatch = Stopwatch.StartNew();
                try
                {
                    var intent = await claims.ClaimNextAsync(
                        host.TenantId,
                        dataset.RunningEngagementId,
                        $"load-worker-{workerIndex}",
                        DateTimeOffset.UtcNow,
                        cancellationToken).ConfigureAwait(false);
                    queueMetrics.Record(stopwatch.Elapsed.TotalMilliseconds, true);
                    if (intent is null)
                    {
                        return;
                    }

                    claimed.Add(intent.Id);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Interlocked.Increment(ref claimExceptions);
                    queueMetrics.Record(stopwatch.Elapsed.TotalMilliseconds, false);
                    return;
                }
            }
        });
        await Task.WhenAll(claimWorkers).ConfigureAwait(false);

        var queueSnapshot = queueMetrics.Snapshot();
        metrics.Add(queueSnapshot);
        measurements["queue.claimed"] = claimed.Count;
        measurements["queue.unique"] = claimed.Distinct().Count();
        measurements["queue.claimExceptions"] = claimExceptions;
        Check(queueSnapshot, QueueClaimP95Ms, 750, failures);

        if (claimed.Count != options.QueueItems || claimed.Distinct().Count() != options.QueueItems)
        {
            failures.Add(
                $"Queue claimed {claimed.Count} intents ({claimed.Distinct().Count()} unique), "
                + $"expected {options.QueueItems} unique.");
        }

        var stopPropagation = await MeasureStopPropagationAsync(dataset, cancellationToken)
            .ConfigureAwait(false);
        measurements["stop.propagationMs"] = stopPropagation;
        if (stopPropagation > StopPropagationMs)
        {
            failures.Add(
                $"Stop propagation took {stopPropagation:F0} ms, above {StopPropagationMs:F0} ms.");
        }

        var recovery = await MeasureRecoveryAsync(dataset, cancellationToken).ConfigureAwait(false);
        measurements["stop.recoveryMs"] = recovery;
        if (recovery > StopPropagationMs)
        {
            failures.Add($"Work did not resume after clearing the stop within {StopPropagationMs:F0} ms.");
        }

        var budget = await MeasureBudgetAsync(dataset, cancellationToken).ConfigureAwait(false);
        measurements["budget.requests"] = budget.Requests;
        measurements["budget.allowed"] = budget.Allowed;
        measurements["budget.exceptions"] = budget.Exceptions;
        if (budget.Allowed != 1 || budget.Exceptions != 0)
        {
            failures.Add(
                $"Budget reservation allowed {budget.Allowed}/{budget.Requests} "
                + $"({budget.Exceptions} exceptions); expected exactly one allowed reservation.");
        }

        return new ScenarioResult(
            "queue-stop-budget",
            failures.Count == 0,
            failures,
            metrics,
            measurements,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["queueWorkers"] = workerCount.ToString(CultureInfo.InvariantCulture),
                ["queueItems"] = options.QueueItems.ToString(CultureInfo.InvariantCulture)
            });
    }

    private async Task<double> MeasureStopPropagationAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        var probe = Task.Run(async () =>
        {
            while (timer.Elapsed < TimeSpan.FromSeconds(8))
            {
                await using var scope = host.Services.CreateAsyncScope();
                var gate = scope.ServiceProvider.GetRequiredService<WorkGate>();
                try
                {
                    using var lease = await gate.AcquireAsync(
                        host.TenantId,
                        dataset.RunningEngagementId,
                        Guid.NewGuid(),
                        "load-stop-probe",
                        cancellationToken).ConfigureAwait(false);
                }
                catch (WorkBlockedException)
                {
                    return timer.Elapsed;
                }

                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            }

            return TimeSpan.MaxValue;
        }, cancellationToken);

        await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        using var response = await host.OperatorClient.PostAsJsonAsync(
            "/api/governance/stop/global",
            new StopRequest("Load test kill-switch probe."),
            LoadJson.Options,
            cancellationToken).ConfigureAwait(false);
        var stopReturnedAt = timer.Elapsed;
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        var blockedAt = await probe.ConfigureAwait(false);
        using var clear = await host.OperatorClient.PostAsync(
            "/api/governance/clear-global-stop", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(clear, cancellationToken).ConfigureAwait(false);

        return blockedAt == TimeSpan.MaxValue
            ? double.PositiveInfinity
            : Math.Max(0, (blockedAt - stopReturnedAt).TotalMilliseconds);
    }

    private async Task<double> MeasureRecoveryAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        var timer = Stopwatch.StartNew();
        await using var scope = host.Services.CreateAsyncScope();
        var gate = scope.ServiceProvider.GetRequiredService<WorkGate>();
        using var lease = await gate.AcquireAsync(
            host.TenantId,
            dataset.RunningEngagementId,
            Guid.NewGuid(),
            "load-recovery-probe",
            cancellationToken).ConfigureAwait(false);
        return timer.Elapsed.TotalMilliseconds;
    }

    private async Task<(int Requests, int Allowed, int Exceptions)> MeasureBudgetAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        var actor = new ActorContext(host.OperatorActor, AuditActorCategory.Human);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var budgets = scope.ServiceProvider.GetRequiredService<BudgetService>();
            await budgets.ConfigureAsync(
                host.TenantId,
                dataset.RunningEngagementId,
                engagementTokenCap: 1,
                engagementTurnCap: 1,
                workerTokenCap: 1,
                workerTurnCap: 1,
                wrapUpThresholdPercent: 80,
                actor,
                "load-budget",
                cancellationToken).ConfigureAwait(false);
        }

        const int RequestCount = 32;
        var allowed = 0;
        var exceptions = 0;
        var tasks = Enumerable.Range(0, RequestCount).Select(async index =>
        {
            await using var scope = host.Services.CreateAsyncScope();
            var budgets = scope.ServiceProvider.GetRequiredService<BudgetService>();
            try
            {
                var decision = await budgets.ReserveAsync(
                    host.TenantId,
                    dataset.RunningEngagementId,
                    $"load-budget-worker-{index}",
                    $"load-budget-intent-{index}",
                    estimatedTokens: 1,
                    cancellationToken).ConfigureAwait(false);
                if (decision.Allowed)
                {
                    Interlocked.Increment(ref allowed);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Interlocked.Increment(ref exceptions);
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return (RequestCount, allowed, exceptions);
    }

    private async Task<ScenarioResult> RunEvidenceCaptureAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        var metrics = new OperationMetrics("evidence.capture");
        var evidenceIds = new ConcurrentBag<Guid>();
        var failureDetails = new ConcurrentBag<string>();
        var failures = new List<string>();

        await Parallel.ForEachAsync(
            Enumerable.Range(0, options.EvidenceItems),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = options.Concurrency,
                CancellationToken = cancellationToken
            },
            async (index, token) =>
            {
                await using var scope = host.Services.CreateAsyncScope();
                var capture = scope.ServiceProvider.GetRequiredService<EvidenceCaptureService>();
                var tenant = scope.ServiceProvider.GetRequiredService<Trex.Application.Identity.ITenantContext>();
                tenant.SetTenant(host.TenantId);
                var stopwatch = Stopwatch.StartNew();
                try
                {
                    var outcome = await capture.CaptureAsync(
                        new EvidenceCaptureInput(
                            host.TenantId,
                            dataset.RunningEngagementId,
                            $"load-evidence-worker-{index % options.Concurrency}",
                            Guid.NewGuid(),
                            "load.echo",
                            1,
                            "http.get",
                            $"load-capture-{index}",
                            DatasetSeeder.AllowedHost,
                            443,
                            $"synthetic request {index} " + new string('r', 8 * 1024),
                            $"synthetic response {index} " + new string('s', 8 * 1024),
                            "text/plain",
                            IsError: false),
                        token).ConfigureAwait(false);
                    metrics.Record(stopwatch.Elapsed.TotalMilliseconds, outcome.Complete);
                    if (outcome.Complete)
                    {
                        evidenceIds.Add(outcome.EvidenceId);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    metrics.Record(stopwatch.Elapsed.TotalMilliseconds, false);
                    failureDetails.Add($"{exception.GetType().Name}: {exception.Message}");
                }
                finally
                {
                    tenant.Clear();
                }
            }).ConfigureAwait(false);

        var snapshot = metrics.Snapshot();
        Check(snapshot, EvidenceP95Ms, 1_500, failures);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
            var stored = await db.EvidenceRecords
                .CountAsync(
                    record => record.TenantId == host.TenantId
                        && record.EngagementId == dataset.RunningEngagementId,
                    cancellationToken)
                .ConfigureAwait(false);
            if (stored < options.EvidenceItems)
            {
                failures.Add($"Stored {stored} evidence records, expected {options.EvidenceItems}.");
            }
        }

        if (evidenceIds.Distinct().Count() != options.EvidenceItems)
        {
            failures.Add(
                $"Captured {evidenceIds.Count} complete outcomes "
                + $"({evidenceIds.Distinct().Count()} unique), expected {options.EvidenceItems}.");
        }

        return new ScenarioResult(
            "evidence-capture",
            failures.Count == 0,
            failures,
            [snapshot],
            new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["captures"] = snapshot.Count,
                ["uniqueEvidence"] = evidenceIds.Distinct().Count()
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["payload"] = "8 KiB request + 8 KiB response per capture",
                ["failureSample"] = string.Join(" | ", failureDetails.Take(3))
            });
    }

    private async Task<ScenarioResult> RunSoakAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        var metrics = new Dictionary<string, OperationMetrics>(StringComparer.Ordinal)
        {
            ["soak.read"] = new("soak.read"),
            ["soak.scope"] = new("soak.scope")
        };
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var workingSetBefore = Process.GetCurrentProcess().WorkingSet64;
        var managedBefore = GC.GetTotalMemory(forceFullCollection: true);

        await RunSoakWorkersAsync(
            dataset,
            Math.Clamp(options.Concurrency / 2, 2, 8),
            TimeSpan.FromSeconds(options.SoakSeconds),
            metrics,
            cancellationToken).ConfigureAwait(false);

        var workingSetAfter = Process.GetCurrentProcess().WorkingSet64;
        var managedAfter = GC.GetTotalMemory(forceFullCollection: true);
        var snapshots = metrics.Values.Select(metric => metric.Snapshot()).ToArray();
        var failures = new List<string>();
        var total = snapshots.Sum(snapshot => snapshot.Count);
        var errors = snapshots.Sum(snapshot => snapshot.Errors);
        var errorRate = total == 0 ? 1 : (double)errors / total;
        if (errorRate > MaxApiErrorRate)
        {
            failures.Add($"Soak error rate {errorRate:P2} exceeded {MaxApiErrorRate:P2}.");
        }

        var workingSetGrowthMb = (workingSetAfter - workingSetBefore) / (1024d * 1024d);
        var managedGrowthMb = (managedAfter - managedBefore) / (1024d * 1024d);
        if (workingSetGrowthMb > 256)
        {
            failures.Add($"Working set grew {workingSetGrowthMb:F0} MiB during the soak window.");
        }

        return new ScenarioResult(
            "soak",
            failures.Count == 0,
            failures,
            snapshots,
            new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["requests"] = total,
                ["errors"] = errors,
                ["errorRate"] = errorRate,
                ["workingSetGrowthMb"] = workingSetGrowthMb,
                ["managedGrowthMb"] = managedGrowthMb
            },
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["soakSeconds"] = options.SoakSeconds.ToString(CultureInfo.InvariantCulture),
                ["note"] = "Mock/model-free and local-target-only; no real provider traffic."
            });
    }

    private async Task RunMixedApiWorkersAsync(
        LoadDataset dataset,
        int concurrency,
        TimeSpan duration,
        Dictionary<string, OperationMetrics> metrics,
        CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(duration);
        var workers = Enumerable.Range(0, concurrency)
            .Select(worker => ApiWorkerAsync(worker, dataset, metrics, stop.Token));
        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private async Task ApiWorkerAsync(
        int worker,
        LoadDataset dataset,
        Dictionary<string, OperationMetrics> metrics,
        CancellationToken cancellationToken)
    {
        var iteration = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var operation = (worker + iteration++) % 4;
            var stopwatch = Stopwatch.StartNew();
            var success = false;
            try
            {
                success = operation switch
                {
                    0 => await MeasureListAsync(cancellationToken).ConfigureAwait(false),
                    1 => await MeasureDetailAsync(dataset, cancellationToken).ConfigureAwait(false),
                    2 => await MeasureScopeAsync(
                        dataset, DatasetSeeder.AllowedHost, expectedAllowed: true, cancellationToken)
                        .ConfigureAwait(false),
                    _ => await MeasureScopeAsync(
                        dataset, DatasetSeeder.DeniedHost, expectedAllowed: false, cancellationToken)
                        .ConfigureAwait(false)
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                success = false;
                _ = exception;
            }

            var name = operation switch
            {
                0 => "api.list",
                1 => "api.detail",
                2 => "scope.allow",
                _ => "scope.deny"
            };
            if (!metrics.TryGetValue(name, out var metric))
            {
                throw new InvalidOperationException($"Metric '{name}' is not configured.");
            }

            metric.Record(stopwatch.Elapsed.TotalMilliseconds, success);
        }
    }

    private async Task<bool> MeasureListAsync(CancellationToken cancellationToken)
    {
        using var response = await host.OperatorClient
            .GetAsync("/api/governance/engagements", cancellationToken)
            .ConfigureAwait(false);
        return response.StatusCode == HttpStatusCode.OK;
    }

    private async Task<bool> MeasureDetailAsync(
        LoadDataset dataset,
        CancellationToken cancellationToken)
    {
        using var response = await host.OperatorClient
            .GetAsync(
                $"/api/governance/engagements/{dataset.RunningEngagementId}",
                cancellationToken)
            .ConfigureAwait(false);
        return response.StatusCode == HttpStatusCode.OK;
    }

    private async Task<bool> MeasureScopeAsync(
        LoadDataset dataset,
        string target,
        bool expectedAllowed,
        CancellationToken cancellationToken)
    {
        using var response = await host.OperatorClient.PostAsJsonAsync(
            $"/api/governance/engagements/{dataset.RunningEngagementId}/scope/evaluate",
            new ScopeEvaluationRequest(target, 443),
            LoadJson.Options,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return false;
        }

        var decision = await response.Content
            .ReadFromJsonAsync<ScopeDecisionView>(LoadJson.Options, cancellationToken)
            .ConfigureAwait(false);
        return decision is not null && decision.IsAllowed == expectedAllowed;
    }

    private async Task RunSoakWorkersAsync(
        LoadDataset dataset,
        int concurrency,
        TimeSpan duration,
        Dictionary<string, OperationMetrics> metrics,
        CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(duration);
        var workers = Enumerable.Range(0, concurrency).Select(async worker =>
        {
            var iteration = 0;
            while (!stop.IsCancellationRequested)
            {
                var useScope = (worker + iteration++) % 2 == 1;
                var stopwatch = Stopwatch.StartNew();
                var success = false;
                try
                {
                    success = useScope
                        ? await MeasureScopeAsync(
                            dataset, DatasetSeeder.AllowedHost, expectedAllowed: true, stop.Token)
                            .ConfigureAwait(false)
                        : await MeasureListAsync(stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    success = false;
                    _ = exception;
                }

                metrics[useScope ? "soak.scope" : "soak.read"].Record(
                    stopwatch.Elapsed.TotalMilliseconds, success);
            }
        });
        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        throw new InvalidOperationException(
            $"Request failed with {(int)response.StatusCode} {response.StatusCode}: {body}");
    }

    private static void Check(
        MetricSnapshot snapshot,
        double p95LimitMs,
        double p99Ms,
        List<string> failures)
    {
        if (snapshot.Count == 0)
        {
            failures.Add($"{snapshot.Name} produced no samples.");
            return;
        }

        if (snapshot.ErrorRate > 0)
        {
            failures.Add($"{snapshot.Name} had {snapshot.Errors}/{snapshot.Count} failures.");
        }

        if (snapshot.P95Ms > p95LimitMs)
        {
            failures.Add(
                $"{snapshot.Name} p95 {snapshot.P95Ms:F0} ms exceeded {p95LimitMs:F0} ms.");
        }

        if (snapshot.P99Ms > p99Ms)
        {
            failures.Add(
                $"{snapshot.Name} p99 {snapshot.P99Ms:F0} ms exceeded {p99Ms:F0} ms.");
        }
    }
}

/// <summary>Samples process and PostgreSQL metrics while scenarios run.</summary>
public sealed class ResourceSampler : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly List<ResourceSample> _samples = [];
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();

    private ResourceSampler(LoadTestHost host)
    {
        _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                var process = Process.GetCurrentProcess();
                var connections = 0;
                try
                {
                    connections = await host.CountDatabaseConnectionsAsync(_stop.Token).ConfigureAwait(false);
                }
                catch (Exception exception) when (
                    exception is not OperationCanceledException && exception is not InvalidOperationException)
                {
                    _ = exception;
                }

                lock (_samples)
                {
                    _samples.Add(new ResourceSample(
                        _elapsed.Elapsed.TotalSeconds,
                        process.WorkingSet64 / (1024d * 1024d),
                        GC.GetTotalMemory(forceFullCollection: false) / (1024d * 1024d),
                        process.Threads.Count,
                        connections));
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), _stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        });
    }

    public IReadOnlyList<ResourceSample> Samples
    {
        get
        {
            lock (_samples)
            {
                return [.. _samples];
            }
        }
    }

    public static ResourceSampler Start(LoadTestHost host) => new(host);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown.
        }

        _stop.Dispose();
    }
}