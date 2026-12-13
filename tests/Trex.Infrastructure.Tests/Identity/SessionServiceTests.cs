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

    private sealed class MutableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}