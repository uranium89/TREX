using Microsoft.EntityFrameworkCore;

using Trex.Infrastructure.HighAvailability;

namespace Trex.Infrastructure.Tests.HighAvailability;

[Collection(PostgresTestGroup.Name)]
public sealed class PlannerLeadershipTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Only_one_replica_holds_planner_leadership_at_a_time()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var first = new PostgresPlannerLeadership(connectionString);
        await using var second = new PostgresPlannerLeadership(connectionString);

        Assert.True(await first.TryAcquireAsync("replica-1"));
        Assert.True(first.IsHeld);
        Assert.False(await second.TryAcquireAsync("replica-2"));
        Assert.False(second.IsHeld);

        await first.ReleaseAsync();
        Assert.False(first.IsHeld);
        Assert.True(await second.TryAcquireAsync("replica-2"));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}