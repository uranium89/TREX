using Microsoft.EntityFrameworkCore;

using Trex.Domain.Agent;
using Trex.Domain.Governance;
using Trex.Infrastructure.Agent;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class IntentClaimStoreTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Concurrent_workers_claim_different_intents()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var plan = Plan.Create(
            "tenant-a", engagementId, "plan-key", "Assess", "graph-v1", "R", "mock", Now);
        var first = Intent.Create(
            "tenant-a", engagementId, plan.Id, IntentKind.Recon, "One",
            "app.lab.example", 443, "http.get", ActionClass.Passive,
            "One.", IntentPolicyOutcome.Allow, Now);
        var second = Intent.Create(
            "tenant-a", engagementId, plan.Id, IntentKind.Report, "Two", null, null, null, null,
            "Two.", IntentPolicyOutcome.Allow, Now.AddSeconds(1));

        await using (var setup = PostgresFixture.CreateDbContext(connectionString))
        {
            await new EfPlanRepository(setup).SaveAsync(plan, [first, second]);
        }

        var claims = await Task.WhenAll(
            ClaimNextAsync(connectionString, engagementId, "worker-1"),
            ClaimNextAsync(connectionString, engagementId, "worker-2"));

        Assert.Equal(2, claims.Count(claim => claim is not null));
        Assert.NotEqual(claims[0]!.Id, claims[1]!.Id);
        var claimed = claims[0]!;
        await using var verify = PostgresFixture.CreateDbContext(connectionString);
        var duplicate = await new EfIntentClaimStore(verify).ClaimAsync(
            "tenant-a", engagementId, claimed.Id, "worker-3", Now.AddMinutes(1));
        Assert.Null(duplicate);
    }

    [Fact]
    public async Task Stale_running_claim_is_recovered()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var plan = Plan.Create(
            "tenant-a", engagementId, "plan-key-2", "Assess", "graph-v1", "R", "mock", Now);
        var intent = Intent.Create(
            "tenant-a", engagementId, plan.Id, IntentKind.Recon, "One",
            "app.lab.example", 443, "http.get", ActionClass.Passive,
            "One.", IntentPolicyOutcome.Allow, Now);

        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await new EfPlanRepository(context).SaveAsync(plan, [intent]);
        var claimed = await new EfIntentClaimStore(context).ClaimNextAsync(
            "tenant-a", engagementId, "worker-old", Now.AddHours(-1));
        Assert.NotNull(claimed);

        var recovered = await new EfIntentClaimStore(context).RecoverStaleAsync(
            "tenant-a", engagementId, Now, maxAttempts: 3, Now);
        Assert.Equal(1, recovered);
        var reclaimed = await new EfIntentClaimStore(context).ClaimNextAsync(
            "tenant-a", engagementId, "worker-new", Now);
        Assert.NotNull(reclaimed);
        Assert.Equal("worker-new", reclaimed.ClaimedBy);
    }

    private static async Task<Intent?> ClaimNextAsync(
        string connectionString,
        Guid engagementId,
        string workerId)
    {
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        return await new EfIntentClaimStore(context).ClaimNextAsync(
            "tenant-a", engagementId, workerId, Now);
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}