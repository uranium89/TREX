using Trex.Application.Identity;
using Trex.Application.Time;

using Trex.Domain.Identity;
namespace Trex.Infrastructure.Tests.Identity;

public sealed class SessionServiceTests
{
    [Fact]
    public async Task A_session_is_created_validated_and_revoked()
    {
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 11, 23, 0, 0, TimeSpan.Zero));
        var store = new InMemoryAuthSessionStore();
        var service = new SessionService(store, clock);
        var user = AuthenticatedUser.Create("user-1", "tenant-a", [TrexRole.Operator]);

        var ticket = await service.CreateAsync(user);
        var validated = await service.ValidateAsync(ticket.Token);

        Assert.NotNull(validated);
        Assert.Equal("user-1", validated.Subject);
        Assert.DoesNotContain(ticket.Token, ticket.Session.SessionHash, StringComparison.Ordinal);
        Assert.Equal(SessionService.Hash(ticket.Token), ticket.Session.SessionHash);

        Assert.True(await service.RevokeAsync(ticket.Token));
        Assert.Null(await service.ValidateAsync(ticket.Token));
    }

    [Fact]
    public async Task An_expired_session_is_not_valid()
    {
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 11, 23, 0, 0, TimeSpan.Zero));
        var service = new SessionService(
            new InMemoryAuthSessionStore(), clock, new SessionOptions { Lifetime = TimeSpan.FromHours(1) });
        var ticket = await service.CreateAsync(
            AuthenticatedUser.Create("user-1", "tenant-a", [TrexRole.Auditor]));

        clock.UtcNow = clock.UtcNow.AddHours(2);
        Assert.Null(await service.ValidateAsync(ticket.Token));
    }

    [Fact]
    public async Task An_unknown_or_tampered_token_is_not_valid()
    {
        var service = new SessionService(
            new InMemoryAuthSessionStore(),
            new MutableClock(DateTimeOffset.UtcNow));

        Assert.Null(await service.ValidateAsync("not-a-session"));
        Assert.Null(await service.ValidateAsync(string.Empty));
    }

    [Fact]
    public async Task An_idle_session_expires_and_activity_is_touched()
    {
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 11, 23, 0, 0, TimeSpan.Zero));
        var store = new InMemoryAuthSessionStore();
        var service = new SessionService(store, clock, new SessionOptions
        {
            Lifetime = TimeSpan.FromHours(8),
            IdleTimeout = TimeSpan.FromMinutes(30),
            TouchInterval = TimeSpan.FromMinutes(1)
        });
        var ticket = await service.CreateAsync(
            AuthenticatedUser.Create("user-1", "tenant-a", [TrexRole.Operator]));

        clock.UtcNow = clock.UtcNow.AddMinutes(10);
        Assert.NotNull(await service.ValidateAsync(ticket.Token));
        var touched = await store.FindAsync(ticket.Session.SessionHash);
        Assert.Equal(clock.UtcNow, touched!.LastSeenAtUtc);

        clock.UtcNow = clock.UtcNow.AddMinutes(31);
        Assert.Null(await service.ValidateAsync(ticket.Token));
    }

    [Fact]
    public async Task Purge_removes_expired_and_idle_sessions()
    {
        var clock = new MutableClock(new DateTimeOffset(2026, 12, 11, 23, 0, 0, TimeSpan.Zero));
        var store = new InMemoryAuthSessionStore();
        var service = new SessionService(store, clock, new SessionOptions
        {
            Lifetime = TimeSpan.FromHours(1),
            IdleTimeout = TimeSpan.FromMinutes(30)
        });
        var user = AuthenticatedUser.Create("user-1", "tenant-a", [TrexRole.Operator]);
        var idle = await service.CreateAsync(user);

        clock.UtcNow = clock.UtcNow.AddMinutes(40);
        var fresh = await service.CreateAsync(user);

        var purged = await store.PurgeAsync(clock.UtcNow, clock.UtcNow.AddMinutes(-30));

        Assert.Equal(1, purged);
        Assert.Null(await store.FindAsync(idle.Session.SessionHash));
        Assert.NotNull(await store.FindAsync(fresh.Session.SessionHash));
    }

    [Fact]
    public void Idle_timeout_and_touch_interval_are_validated()
    {
        Assert.Throws<InvalidOperationException>(() => new SessionOptions
        {
            Lifetime = TimeSpan.FromHours(1),
            IdleTimeout = TimeSpan.FromHours(2)
        }.Validate());
        Assert.Throws<InvalidOperationException>(() => new SessionOptions
        {
            IdleTimeout = TimeSpan.FromMinutes(5),
            TouchInterval = TimeSpan.FromMinutes(10)
        }.Validate());
    }

    private sealed class MutableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}