using Trex.Application.Governance;
using Trex.Application.Sandbox;
using Trex.Domain.Governance;

namespace Trex.Infrastructure.Tests.Sandbox;

public sealed class HostNoiseGovernorTests
{
    private static readonly Guid EngagementId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Per_host_rate_limit_is_enforced()
    {
        var governor = CreateGovernor();
        var policy = Policy(rate: (2, TimeSpan.FromMinutes(1)), burst: (10, TimeSpan.FromSeconds(1)));

        await using var first = await AcquireLeaseAsync(governor, "example.com", policy);
        await using var second = await AcquireLeaseAsync(governor, "example.com", policy);
        var third = await governor.TryAcquireAsync(
            "tenant-a", EngagementId, "example.com", policy, Now);

        Assert.False(third.Allowed);
        Assert.Contains("rate limit", third.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Per_host_burst_limit_is_enforced_and_recovers_after_the_window()
    {
        var governor = CreateGovernor();
        var policy = Policy(rate: (100, TimeSpan.FromMinutes(1)), burst: (1, TimeSpan.FromSeconds(1)));

        await using var first = await AcquireLeaseAsync(governor, "example.com", policy);
        var second = await governor.TryAcquireAsync(
            "tenant-a", EngagementId, "example.com", policy, Now);
        Assert.False(second.Allowed);
        Assert.Contains("burst", second.Reason, StringComparison.OrdinalIgnoreCase);

        await using var later = await AcquireLeaseAsync(
            governor, "example.com", policy, Now.AddSeconds(2));
    }

    [Fact]
    public async Task Per_host_concurrency_limit_is_enforced()
    {
        var governor = CreateGovernor();
        var policy = Policy(
            rate: (100, TimeSpan.FromMinutes(1)),
            burst: (100, TimeSpan.FromSeconds(1)),
            concurrency: 2);

        var first = await AcquireLeaseAsync(governor, "example.com", policy);
        var second = await AcquireLeaseAsync(governor, "example.com", policy);
        var third = await governor.TryAcquireAsync(
            "tenant-a", EngagementId, "example.com", policy, Now);

        Assert.False(third.Allowed);
        Assert.Contains("concurrency", third.Reason, StringComparison.OrdinalIgnoreCase);

        await first.DisposeAsync();
        await using var fourth = await AcquireLeaseAsync(governor, "example.com", policy);
        await second.DisposeAsync();
    }

    [Fact]
    public async Task Host_identity_normalization_shares_one_budget()
    {
        var governor = CreateGovernor();
        var policy = Policy(rate: (1, TimeSpan.FromMinutes(1)), burst: (10, TimeSpan.FromSeconds(1)));

        var first = await AcquireAsync(governor, "Example.COM.", policy);
        Assert.True(first.Allowed);
        var second = await governor.TryAcquireAsync(
            "tenant-a", EngagementId, "example.com", policy, Now);

        Assert.True(first.Allowed);
        Assert.False(second.Allowed);
    }

    [Fact]
    public async Task Ip_literal_variants_share_one_budget()
    {
        var governor = CreateGovernor();
        var policy = Policy(rate: (1, TimeSpan.FromMinutes(1)), burst: (10, TimeSpan.FromSeconds(1)));

        var first = await AcquireAsync(governor, "[::ffff:127.0.0.1]", policy);
        Assert.True(first.Allowed);
        var second = await governor.TryAcquireAsync(
            "tenant-a", EngagementId, "127.0.0.1", policy, Now);

        Assert.True(first.Allowed);
        Assert.False(second.Allowed);
    }

    [Fact]
    public async Task Ambiguous_host_is_denied_before_consuming_a_budget()
    {
        var governor = CreateGovernor();
        var policy = Policy(rate: (10, TimeSpan.FromMinutes(1)), burst: (10, TimeSpan.FromSeconds(1)));

        var denied = await governor.TryAcquireAsync(
            "tenant-a", EngagementId, "evil.test/path", policy, Now);

        Assert.False(denied.Allowed);
        Assert.Contains("ambiguous", denied.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cancellation_is_propagated()
    {
        var governor = CreateGovernor();
        var policy = Policy(rate: (10, TimeSpan.FromMinutes(1)), burst: (10, TimeSpan.FromSeconds(1)));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => governor.TryAcquireAsync(
                "tenant-a", EngagementId, "example.com", policy, Now, cancellation.Token));
    }

    [Fact]
    public void Policy_is_derived_from_RoE_rate_limits()
    {
        var policy = HostNoisePolicy.FromRoe(
        [
            RateLimit.Create("host-rate", 5, TimeSpan.FromSeconds(30)),
            RateLimit.Create("host-burst", 2, TimeSpan.FromSeconds(1)),
            RateLimit.Create("host-concurrency", 3, TimeSpan.FromMinutes(1))
        ]);

        Assert.Equal(5, policy.Rate.MaxActions);
        Assert.Equal(TimeSpan.FromSeconds(30), policy.Rate.Window);
        Assert.Equal(2, policy.Burst.MaxActions);
        Assert.Equal(3, policy.MaxConcurrency);
    }

    [Fact]
    public void Policy_rejects_an_out_of_range_concurrency_limit()
    {
        Assert.Throws<ArgumentException>(() => HostNoisePolicy.FromRoe(
            [RateLimit.Create("host-concurrency", 1000, TimeSpan.FromMinutes(1))]));
    }

    [Fact]
    public void Bounded_retry_caps_attempts_and_delay()
    {
        var policy = new BoundedRetryPolicy
        {
            MaxAttempts = 3,
            BaseDelay = TimeSpan.FromMilliseconds(200),
            MaxDelay = TimeSpan.FromMilliseconds(500)
        };

        Assert.True(policy.ShouldRetry(1, 429));
        Assert.True(policy.ShouldRetry(2, 503));
        Assert.False(policy.ShouldRetry(3, 429));
        Assert.False(policy.ShouldRetry(1, 200));
        Assert.Equal(TimeSpan.FromMilliseconds(200), policy.DelayFor(1));
        Assert.Equal(TimeSpan.FromMilliseconds(400), policy.DelayFor(2));
        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.DelayFor(3));
        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.DelayFor(20));
    }

    private static HostNoiseGovernor CreateGovernor() =>
        new(new RateLimitService(new InMemoryRateLimitStore()), new HostConcurrencyLimiter());

    private static HostNoisePolicy Policy(
        (int Max, TimeSpan Window) rate,
        (int Max, TimeSpan Window) burst,
        int concurrency = 8) =>
        HostNoisePolicy.FromRoe(
        [
            RateLimit.Create(HostNoisePolicy.RateLimitName, rate.Max, rate.Window),
            RateLimit.Create(HostNoisePolicy.BurstLimitName, burst.Max, burst.Window),
            RateLimit.Create(HostNoisePolicy.ConcurrencyLimitName, concurrency, TimeSpan.FromMinutes(1))
        ]);

    private static Task<HostNoiseAcquisition> AcquireAsync(
        HostNoiseGovernor governor,
        string host,
        HostNoisePolicy policy,
        DateTimeOffset? now = null) =>
        governor.TryAcquireAsync(
            "tenant-a", EngagementId, host, policy, now ?? Now);

    private static async Task<IHostNoiseLease> AcquireLeaseAsync(
        HostNoiseGovernor governor,
        string host,
        HostNoisePolicy policy,
        DateTimeOffset? now = null)
    {
        var acquisition = await AcquireAsync(governor, host, policy, now);
        Assert.True(acquisition.Allowed, acquisition.Reason);
        return acquisition.Lease!;
    }

    private sealed class InMemoryRateLimitStore : IRateLimitStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<(string Tenant, Guid Engagement, string Bucket, string Name), Row> _rows = [];

        public Task<RateLimitDecision> CheckAsync(
            string tenantId,
            Guid engagementId,
            IReadOnlyList<RateLimit> limits,
            string bucket,
            int cost,
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                long remaining = long.MaxValue;
                foreach (var limit in limits)
                {
                    var key = (tenantId, engagementId, bucket, limit.Name);
                    if (!_rows.TryGetValue(key, out var row)
                        || row.WindowStartUtc <= now.Subtract(limit.Window))
                    {
                        remaining = Math.Min(remaining, limit.MaxActions - cost);
                        continue;
                    }

                    var available = limit.MaxActions - row.Count;
                    if (available < cost)
                    {
                        return Task.FromResult(
                            RateLimitDecision.Deny(limit.Name, row.WindowStartUtc.Add(limit.Window)));
                    }

                    remaining = Math.Min(remaining, available - cost);
                }

                return Task.FromResult(RateLimitDecision.Allow(remaining));
            }
        }

        public Task<RateLimitDecision> TryConsumeAsync(
            string tenantId,
            Guid engagementId,
            IReadOnlyList<RateLimit> limits,
            string bucket,
            int cost,
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                long remaining = long.MaxValue;
                foreach (var limit in limits)
                {
                    var key = (tenantId, engagementId, bucket, limit.Name);
                    if (!_rows.TryGetValue(key, out var row)
                        || row.WindowStartUtc <= now.Subtract(limit.Window))
                    {
                        row = new Row(now, 0);
                    }

                    if (row.Count + cost > limit.MaxActions)
                    {
                        _rows[key] = row;
                        return Task.FromResult(
                            RateLimitDecision.Deny(limit.Name, row.WindowStartUtc.Add(limit.Window)));
                    }

                    _rows[key] = new Row(row.WindowStartUtc, row.Count + cost);
                    remaining = Math.Min(remaining, limit.MaxActions - row.Count - cost);
                }

                return Task.FromResult(RateLimitDecision.Allow(Math.Max(0, remaining)));
            }
        }

        private sealed record Row(DateTimeOffset WindowStartUtc, int Count);
    }
}