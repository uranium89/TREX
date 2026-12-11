using Microsoft.EntityFrameworkCore;

using Trex.Application.Engagements;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Infrastructure.Engagements;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class EngagementRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Added_engagement_round_trips_and_is_tenant_scoped()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfEngagementRepository(context);
        var engagement = NewEngagement();

        await repository.AddAsync(engagement);

        var found = await repository.FindAsync("tenant-a", engagement.Id);
        Assert.NotNull(found);
        Assert.Equal(EngagementState.Draft, found.State);

        Assert.Null(await repository.FindAsync("tenant-b", engagement.Id));
        Assert.Empty(await repository.ListAsync("tenant-b"));
        Assert.Single(await repository.ListAsync("tenant-a"));
    }

    [Fact]
    public async Task Saved_transition_is_persisted()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfEngagementRepository(context);
        var engagement = NewEngagement();
        await repository.AddAsync(engagement);

        var loaded = await repository.FindAsync("tenant-a", engagement.Id);
        loaded!.Apply(
            EngagementTransitionKind.SubmitForApproval,
            "human-1",
            AuditActorCategory.Human,
            Now.AddMinutes(1),
            "corr-1");
        await repository.SaveAsync(loaded, expectedVersion: 0);

        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var found = await new EfEngagementRepository(verifyContext).FindAsync("tenant-a", engagement.Id);
        Assert.Equal(EngagementState.PendingApproval, found!.State);
        Assert.Equal(1, found.Version);
    }

    [Fact]
    public async Task Concurrent_transition_loses_and_is_reported()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var setupContext = PostgresFixture.CreateDbContext(connectionString);
        var setupRepository = new EfEngagementRepository(setupContext);
        var engagement = NewEngagement();
        await setupRepository.AddAsync(engagement);

        await using var firstContext = PostgresFixture.CreateDbContext(connectionString);
        await using var secondContext = PostgresFixture.CreateDbContext(connectionString);
        var first = await new EfEngagementRepository(firstContext).FindAsync("tenant-a", engagement.Id);
        var second = await new EfEngagementRepository(secondContext).FindAsync("tenant-a", engagement.Id);

        first!.Apply(
            EngagementTransitionKind.SubmitForApproval,
            "human-1",
            AuditActorCategory.Human,
            Now.AddMinutes(1),
            "corr-first");
        second!.Apply(
            EngagementTransitionKind.Abort,
            "human-2",
            AuditActorCategory.Human,
            Now.AddMinutes(2),
            "corr-second");

        await new EfEngagementRepository(firstContext).SaveAsync(first, expectedVersion: 0);

        await Assert.ThrowsAsync<EngagementConcurrencyException>(
            () => new EfEngagementRepository(secondContext).SaveAsync(second, expectedVersion: 0));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }

    private static Engagement NewEngagement() =>
        Engagement.Create("tenant-a", "lab assessment", "human-1", AuditActorCategory.Human, Now, "corr-0");
}