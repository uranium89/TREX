using Trex.Api.Identity;

namespace Trex.Api.Tests;

public sealed class LoginAttemptLimiterTests
{
    [Fact]
    public void One_client_hammering_many_accounts_is_bounded_per_client()
    {
        var limiter = new LoginAttemptLimiter(TimeProvider.System);

        for (var attempt = 0; attempt < LoginAttemptLimiter.PerClientLimit; attempt++)
        {
            Assert.True(limiter.TryAcquire("login", "192.0.2.10", $"user{attempt}@example.com", out _));
        }

        Assert.False(limiter.TryAcquire("login", "192.0.2.10", "fresh@example.com", out var retryAfter));
        Assert.True(retryAfter > TimeSpan.Zero);

        // A different client is unaffected.
        Assert.True(limiter.TryAcquire("login", "192.0.2.11", "fresh@example.com", out _));
    }

    [Fact]
    public void Spraying_one_account_from_many_clients_is_bounded_per_account()
    {
        var limiter = new LoginAttemptLimiter(TimeProvider.System);

        for (var attempt = 0; attempt < LoginAttemptLimiter.PerAccountLimit; attempt++)
        {
            Assert.True(limiter.TryAcquire("login", $"198.51.100.{attempt}", "victim@example.com", out _));
        }

        Assert.False(limiter.TryAcquire("login", "198.51.100.250", "victim@example.com", out var retryAfter));
        Assert.True(retryAfter > TimeSpan.Zero);
    }

    [Fact]
    public void A_spray_across_accounts_and_clients_hits_the_global_partition()
    {
        var limiter = new LoginAttemptLimiter(TimeProvider.System);

        for (var attempt = 0; attempt < LoginAttemptLimiter.GlobalLimit; attempt++)
        {
            Assert.True(limiter.TryAcquire(
                "login", $"203.0.113.{attempt % 200}", $"user{attempt}@example.com", out _));
        }

        Assert.False(limiter.TryAcquire("login", "203.0.113.1", "another@example.com", out var retryAfter));
        Assert.True(retryAfter > TimeSpan.Zero);
    }

    [Fact]
    public void A_window_resets_after_it_expires()
    {
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero));
        var limiter = new LoginAttemptLimiter(time);

        for (var attempt = 0; attempt < LoginAttemptLimiter.PerClientLimit; attempt++)
        {
            Assert.True(limiter.TryAcquire("login", "192.0.2.10", $"user{attempt}@example.com", out _));
        }

        Assert.False(limiter.TryAcquire("login", "192.0.2.10", "next@example.com", out _));

        time.Now = time.Now.Add(LoginAttemptLimiter.Window).Add(TimeSpan.FromSeconds(1));

        Assert.True(limiter.TryAcquire("login", "192.0.2.10", "next@example.com", out _));
    }

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}