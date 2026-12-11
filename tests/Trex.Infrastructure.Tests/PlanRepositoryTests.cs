using Microsoft.EntityFrameworkCore;

using Trex.Domain.Agent;
using Trex.Domain.Governance;
using Trex.Infrastructure.Agent;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class PlanRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Plan_and_intents_round_trip_and_replan_returns_existing_plan()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var plan = Plan.Create(
            "tenant-a", engagementId, "plan-key", "Assess", "graph-v1", "Rationale", "mock", Now);
        var intent = Intent.Create(
            "tenant-a", engagementId, plan.Id, IntentKind.Recon, "Read login",
            "app.lab.example", 443, "http.get", ActionClass.Passive,
            "Baseline.", IntentPolicyOutcome.Allow, Now);

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var repository = new EfPlanRepository(context);
            var saved = await repository.SaveAsync(plan, [intent]);
            Assert.Equal(plan.Id, saved.Id);
            var duplicate = await repository.SaveAsync(plan, [intent]);
            Assert.Equal(plan.Id, duplicate.Id);
        }

        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var found = await new EfPlanRepository(verifyContext)
            .FindByKeyAsync("tenant-a", engagementId, "plan-key");
        var intents = await new EfPlanRepository(verifyContext)
            .ListIntentsAsync("tenant-a", engagementId);

        Assert.NotNull(found);
        Assert.Single(intents);
        Assert.Equal("http.get", intents[0].ActionName);
        Assert.Equal(ActionClass.Passive, intents[0].ActionClass);
        Assert.Null(await new EfPlanRepository(verifyContext)
            .FindByKeyAsync("tenant-b", engagementId, "plan-key"));
    }

    [Fact]
    public async Task Intent_state_updates_require_matching_revision()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        var plan = Plan.Create(
            "tenant-a", engagementId, "plan-key-2", "Assess", "graph-v1", "R", "mock", Now);
        var intent = Intent.Create(
            "tenant-a", engagementId, plan.Id, IntentKind.Report, "Report", null, null, null, null,
            "Report.", IntentPolicyOutcome.Allow, Now);

        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfPlanRepository(context);
        await repository.SaveAsync(plan, [intent]);
        var loaded = await repository.FindIntentAsync("tenant-a", engagementId, intent.Id);
        loaded!.Claim("worker-1", Now.AddMinutes(1));

        await repository.SaveIntentAsync(loaded, expectedRevision: 0);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => repository.SaveIntentAsync(loaded, expectedRevision: 0));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}