using Microsoft.EntityFrameworkCore;

using Trex.Application.Llm;
using Trex.Domain.Llm;
using Trex.Infrastructure.Llm;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class BudgetAccountingTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Reservation_reconcile_and_restart_are_persisted()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var policy = NewPolicy(engagementId);
            await new EfBudgetPolicyRepository(context).AddAsync(policy);
            var store = new EfBudgetAccountingStore(context);

            var reservation = await store.TryReserveAsync(
                policy, "tenant-a", engagementId, "worker-1", "intent-1", 40, Now);
            Assert.NotNull(reservation);

            await store.ReconcileAsync("tenant-a", reservation.Id, actualTokens: 25, isEstimated: false, Now);
        }

        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var usage = await new EfBudgetAccountingStore(verifyContext)
            .GetUsageAsync("tenant-a", engagementId);
        Assert.Equal(25, usage.Single(item => item.Scope == BudgetScope.Engagement).TokensUsed);
        Assert.Equal(1, usage.Single(item => item.Scope == BudgetScope.Engagement).TurnsUsed);
    }

    [Fact]
    public async Task Concurrent_reservations_cannot_exceed_the_cap()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            await new EfBudgetPolicyRepository(context).AddAsync(NewPolicy(engagementId));
        }

        var tasks = Enumerable.Range(0, 5).Select(async index =>
        {
            await using var context = PostgresFixture.CreateDbContext(connectionString);
            var store = new EfBudgetAccountingStore(context);
            return await store.TryReserveAsync(
                NewPolicy(engagementId),
                "tenant-a",
                engagementId,
                $"worker-{index}",
                $"intent-{index}",
                40,
                Now);
        });

        var reservations = await Task.WhenAll(tasks);
        Assert.Equal(2, reservations.Count(item => item is not null));

        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var usage = await new EfBudgetAccountingStore(verifyContext)
            .GetUsageAsync("tenant-a", engagementId);
        Assert.True(usage.Single(item => item.Scope == BudgetScope.Engagement).TokensUsed <= 100);
    }

    [Fact]
    public async Task Worker_cap_is_enforced_independently()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var policy = NewPolicy(engagementId, workerTokenCap: 30);
        await new EfBudgetPolicyRepository(context).AddAsync(policy);

        var reservation = await new EfBudgetAccountingStore(context).TryReserveAsync(
            policy, "tenant-a", engagementId, "worker-1", "intent-1", 31, Now);

        Assert.Null(reservation);
    }

    [Fact]
    public async Task Reconciled_actual_can_exhaust_future_reservations()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var engagementId = Guid.NewGuid();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var policy = NewPolicy(engagementId);
        await new EfBudgetPolicyRepository(context).AddAsync(policy);
        var store = new EfBudgetAccountingStore(context);

        var reservation = await store.TryReserveAsync(
            policy, "tenant-a", engagementId, "worker-1", "intent-1", 10, Now);
        await store.ReconcileAsync("tenant-a", reservation!.Id, actualTokens: 90, isEstimated: false, Now);

        var next = await store.TryReserveAsync(
            policy, "tenant-a", engagementId, "worker-1", "intent-2", 20, Now);

        Assert.Null(next);
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }

    private static BudgetPolicy NewPolicy(Guid engagementId, long workerTokenCap = 100) =>
        BudgetPolicy.Create(
            "tenant-a",
            engagementId,
            engagementTokenCap: 100,
            engagementTurnCap: 10,
            workerTokenCap,
            workerTurnCap: 10,
            wrapUpThresholdPercent: 10,
            createdAtUtc: Now,
            actorId: "human-1");
}