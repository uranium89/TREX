using System.Collections.Concurrent;

using Trex.Application.Governance;
using Trex.Domain.Governance;
using Trex.Domain.Scope;

namespace Trex.Application.Sandbox;

/// <summary>
/// Per-host limits derived from the approved RoE. Reserved rate-limit names let a customer
/// tighten the governor without a schema change:
/// <list type="bullet">
/// <item><c>host-rate</c> — requests per host per window.</item>
/// <item><c>host-burst</c> — short-window burst per host.</item>
/// <item><c>host-concurrency</c> — concurrent requests per host (MaxActions).</item>
/// </list>
/// Missing entries use conservative defaults; a model or tool cannot raise them.
/// </summary>
public sealed record HostNoisePolicy
{
    public const string RateLimitName = "host-rate";
    public const string BurstLimitName = "host-burst";
    public const string ConcurrencyLimitName = "host-concurrency";

    private HostNoisePolicy(RateLimit rate, RateLimit burst, int maxConcurrency)
    {
        Rate = rate;
        Burst = burst;
        MaxConcurrency = maxConcurrency;
    }

    public RateLimit Rate { get; }

    public RateLimit Burst { get; }

    public int MaxConcurrency { get; }

    public static HostNoisePolicy Default { get; } = new(
        RateLimit.Create(RateLimitName, 30, TimeSpan.FromMinutes(1)),
        RateLimit.Create(BurstLimitName, 10, TimeSpan.FromSeconds(1)),
        maxConcurrency: 2);

    public static HostNoisePolicy FromRoe(IReadOnlyList<RateLimit> limits)
    {
        ArgumentNullException.ThrowIfNull(limits);

        var rate = Find(limits, RateLimitName) ?? Default.Rate;
        var burst = Find(limits, BurstLimitName) ?? Default.Burst;
        var concurrency = Find(limits, ConcurrencyLimitName)?.MaxActions ?? Default.MaxConcurrency;
        if (concurrency is < 1 or > 64)
        {
            throw new ArgumentException(
                "The host concurrency limit must be between 1 and 64.",
                nameof(limits));
        }

        return new HostNoisePolicy(rate, burst, concurrency);
    }

    private static RateLimit? Find(IReadOnlyList<RateLimit> limits, string name) =>
        limits.FirstOrDefault(limit =>
            string.Equals(limit.Name, name, StringComparison.OrdinalIgnoreCase));
}

public interface IHostNoiseLease : IAsyncDisposable
{
    string Host { get; }
}

public sealed record HostNoiseAcquisition(
    bool Allowed,
    string Reason,
    string Host,
    IHostNoiseLease? Lease)
{
    public static HostNoiseAcquisition Allow(string host, IHostNoiseLease lease) =>
        new(true, "The host noise budget allows the request.", host, lease);

    public static HostNoiseAcquisition Deny(string host, string reason) =>
        new(false, reason, host, null);
}

/// <summary>
/// Enforces per-host rate, burst, and concurrency limits before tool execution. Rate and
/// burst use the durable engagement counters; concurrency is process-local and is extended
/// to distributed coordination with the HA work in M5.
/// </summary>
public sealed class HostNoiseGovernor
{
    private readonly RateLimitService _rateLimits;
    private readonly HostConcurrencyLimiter _concurrency;

    public HostNoiseGovernor(RateLimitService rateLimits, HostConcurrencyLimiter concurrency)
    {
        _rateLimits = rateLimits ?? throw new ArgumentNullException(nameof(rateLimits));
        _concurrency = concurrency ?? throw new ArgumentNullException(nameof(concurrency));
    }

    public async Task<HostNoiseAcquisition> TryAcquireAsync(
        string tenantId,
        Guid engagementId,
        string host,
        HostNoisePolicy policy,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        cancellationToken.ThrowIfCancellationRequested();

        string normalizedHost;
        try
        {
            normalizedHost = HostIdentity.Normalize(host);
        }
        catch (ArgumentException exception)
        {
            return HostNoiseAcquisition.Deny(
                host.Trim(),
                $"The target host identity is ambiguous: {exception.Message}");
        }

        var key = $"{tenantId}|{engagementId:D}|{normalizedHost}";
        var lease = _concurrency.TryAcquire(key, policy.MaxConcurrency);
        if (lease is null)
        {
            return HostNoiseAcquisition.Deny(
                normalizedHost,
                $"Per-host concurrency limit {policy.MaxConcurrency} is exhausted.");
        }

        try
        {
            var rateCheck = await _rateLimits
                .CheckAsync(
                    tenantId,
                    engagementId,
                    [policy.Rate],
                    $"host-rate:{normalizedHost}",
                    1,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!rateCheck.Allowed)
            {
                lease.Dispose();
                return HostNoiseAcquisition.Deny(
                    normalizedHost,
                    $"Per-host rate limit is exhausted. {rateCheck.Reason}");
            }

            var burstCheck = await _rateLimits
                .CheckAsync(
                    tenantId,
                    engagementId,
                    [policy.Burst],
                    $"host-burst:{normalizedHost}",
                    1,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!burstCheck.Allowed)
            {
                lease.Dispose();
                return HostNoiseAcquisition.Deny(
                    normalizedHost,
                    $"Per-host burst limit is exhausted. {burstCheck.Reason}");
            }

            var rateConsume = await _rateLimits
                .TryConsumeAsync(
                    tenantId,
                    engagementId,
                    [policy.Rate],
                    $"host-rate:{normalizedHost}",
                    1,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!rateConsume.Allowed)
            {
                lease.Dispose();
                return HostNoiseAcquisition.Deny(normalizedHost, rateConsume.Reason);
            }

            var burstConsume = await _rateLimits
                .TryConsumeAsync(
                    tenantId,
                    engagementId,
                    [policy.Burst],
                    $"host-burst:{normalizedHost}",
                    1,
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!burstConsume.Allowed)
            {
                lease.Dispose();
                return HostNoiseAcquisition.Deny(normalizedHost, burstConsume.Reason);
            }

            return HostNoiseAcquisition.Allow(
                normalizedHost,
                new NoiseLease(normalizedHost, lease));
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private sealed class NoiseLease(string host, HostConcurrencyLease concurrency) : IHostNoiseLease
    {
        private int _released;

        public string Host { get; } = host;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                concurrency.Dispose();
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Bounds concurrent work per host without blocking the caller.</summary>
public sealed class HostConcurrencyLimiter
{
    private readonly ConcurrentDictionary<string, Gate> _gates = new(StringComparer.Ordinal);
    private readonly object _sync = new();

    public HostConcurrencyLease? TryAcquire(string key, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        Gate gate;
        lock (_sync)
        {
            gate = _gates.GetOrAdd(key, _ => new Gate(limit));
            if (gate.Limit != limit)
            {
                gate = new Gate(limit);
                _gates[key] = gate;
            }
        }

        return gate.Semaphore.Wait(0) ? new HostConcurrencyLease(gate.Semaphore) : null;
    }

    private sealed record Gate(int Limit)
    {
        public SemaphoreSlim Semaphore { get; } = new(Limit, Limit);
    }
}

public sealed class HostConcurrencyLease : IDisposable
{
    private readonly SemaphoreSlim _semaphore;
    private int _released;

    internal HostConcurrencyLease(SemaphoreSlim semaphore)
    {
        _semaphore = semaphore;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
        {
            _semaphore.Release();
        }
    }
}

/// <summary>
/// Bounded retry policy for transient throttling responses. Retries are capped and delays
/// grow exponentially up to <see cref="MaxDelay"/>; there is no unbounded loop.
/// </summary>
public sealed record BoundedRetryPolicy
{
    public int MaxAttempts { get; init; } = 3;

    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(200);

    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(2);

    public bool ShouldRetry(int completedAttempts, int? statusCode) =>
        completedAttempts < MaxAttempts && statusCode is 429 or 503;

    public TimeSpan DelayFor(int completedAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(completedAttempts, 1);
        var factor = Math.Pow(2, Math.Min(completedAttempts - 1, 10));
        var ticks = Math.Min(
            BaseDelay.Ticks * factor,
            MaxDelay.Ticks);
        return TimeSpan.FromTicks((long)ticks);
    }
}