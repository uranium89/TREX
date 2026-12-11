using Microsoft.EntityFrameworkCore;

using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Infrastructure.Governance;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class StopStateRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Global_and_engagement_stops_round_trip()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfStopStateRepository(context);
        var engagementId = Guid.NewGuid();

        var global = StopState.Create(
            StopState.GlobalTenantId,
            StopScope.Global,
            Guid.Empty,
            "human-1",
            AuditActorCategory.Human,
            "platform incident",
            Now);
        var engagement = StopState.Create(
            "tenant-a",
            StopScope.Engagement,
            engagementId,
            "human-1",
            AuditActorCategory.Human,
            "operator abort",
            Now);

        await repository.AddAsync(global);
        await repository.AddAsync(engagement);

        var storedGlobal = await repository.FindAsync(StopState.GlobalTenantId, StopScope.Global, Guid.Empty);
        var storedEngagement = await repository.FindAsync("tenant-a", StopScope.Engagement, engagementId);

        Assert.True(storedGlobal!.IsStopped);
        Assert.True(storedEngagement!.IsStopped);
        Assert.Equal("operator abort", storedEngagement.Reason);
        Assert.Null(await repository.FindAsync("tenant-b", StopScope.Engagement, engagementId));
    }

    [Fact]
    public async Task Clear_is_persisted_and_durable()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfStopStateRepository(context);
        var engagementId = Guid.NewGuid();
        var state = StopState.Create(
            "tenant-a",
            StopScope.Engagement,
            engagementId,
            "human-1",
            AuditActorCategory.Human,
            "stop",
            Now);
        await repository.AddAsync(state);

        var loaded = await repository.FindAsync("tenant-a", StopScope.Engagement, engagementId);
        loaded!.Clear("human-2", AuditActorCategory.Human, Now.AddMinutes(1));
        await repository.SaveAsync(loaded, expectedRevision: 1);

        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var stored = await new EfStopStateRepository(verifyContext)
            .FindAsync("tenant-a", StopScope.Engagement, engagementId);
        Assert.False(stored!.IsStopped);
        Assert.Equal("human-2", stored.ClearedBy);
        Assert.Equal(2, stored.Revision);
    }

    [Fact]
    public async Task Concurrent_stop_update_is_rejected()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfStopStateRepository(context);
        var engagementId = Guid.NewGuid();
        await repository.AddAsync(StopState.Create(
            "tenant-a", StopScope.Engagement, engagementId,
            "human-1", AuditActorCategory.Human, "stop", Now));

        await using var firstContext = PostgresFixture.CreateDbContext(connectionString);
        await using var secondContext = PostgresFixture.CreateDbContext(connectionString);
        var first = await new EfStopStateRepository(firstContext)
            .FindAsync("tenant-a", StopScope.Engagement, engagementId);
        var second = await new EfStopStateRepository(secondContext)
            .FindAsync("tenant-a", StopScope.Engagement, engagementId);

        first!.Stop("human-2", AuditActorCategory.Human, "second", Now.AddMinutes(1));
        second!.Stop("human-3", AuditActorCategory.Human, "third", Now.AddMinutes(2));

        await new EfStopStateRepository(firstContext).SaveAsync(first, expectedRevision: 1);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new EfStopStateRepository(secondContext).SaveAsync(second, expectedRevision: 1));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}