using Microsoft.EntityFrameworkCore;

using Trex.Domain.Governance;
using Trex.Infrastructure.Governance;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class RateLimitStoreTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Window_limit_and_reset_are_enforced()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var limits = new[] { RateLimit.Create("actions", 2, TimeSpan.FromMinutes(1)) };

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var store = new EfRateLimitStore(context);
            Assert.True((await store.TryConsumeAsync("tenant-a", engagementId, limits, "tool", 1, Now)).Allowed);
            Assert.True((await store.TryConsumeAsync("tenant-a", engagementId, limits, "tool", 1, Now)).Allowed);
            Assert.False((await store.TryConsumeAsync("tenant-a", engagementId, limits, "tool", 1, Now)).Allowed);
            Assert.False((await store.CheckAsync("tenant-a", engagementId, limits, "tool", 1, Now)).Allowed);
            Assert.True((await store.TryConsumeAsync(
                "tenant-a", engagementId, limits, "tool", 1, Now.AddMinutes(2))).Allowed);
        }
    }

    [Fact]
    public async Task Concurrent_consumers_cannot_exceed_the_limit()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var limits = new[] { RateLimit.Create("actions", 3, TimeSpan.FromMinutes(1)) };

        var tasks = Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var context = PostgresFixture.CreateDbContext(connectionString);
            return await new EfRateLimitStore(context)
                .TryConsumeAsync("tenant-a", engagementId, limits, "tool", 1, Now);
        });
        var results = await Task.WhenAll(tasks);

        Assert.Equal(3, results.Count(result => result.Allowed));
        Assert.Equal(5, results.Count(result => !result.Allowed));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}