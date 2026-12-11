using Microsoft.EntityFrameworkCore;

using Trex.Application.Governance;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Domain.Scope;
using Trex.Infrastructure.Governance;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class RoeRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Roe_round_trips_with_scope_actions_and_rate_limits()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfRoeRepository(context);
        var engagementId = Guid.NewGuid();
        var roe = NewDraft(engagementId, version: 1);

        await repository.AddAsync(roe);

        var found = await repository.FindAsync("tenant-a", roe.EngagementId, 1);
        Assert.NotNull(found);
        Assert.Equal(roe.DocumentHash, found.DocumentHash);
        Assert.Equal("app.lab.example", found.AllowRules[0].Pattern);
        Assert.Equal(ScopeTargetType.WildcardDomain, found.AllowRules[1].TargetType);
        Assert.Equal(PortRange.Create(443, 443), found.AllowRules[0].Ports);
        Assert.Equal([ActionClass.Passive, ActionClass.ActiveRead, ActionClass.Destructive], found.PermittedActionClasses);
        Assert.Equal("actions", found.RateLimits[0].Name);
        Assert.Equal(TimeSpan.FromMinutes(1), found.RateLimits[0].Window);
        Assert.Null(await repository.FindAsync("tenant-b", roe.EngagementId, 1));
    }

    [Fact]
    public async Task Approval_and_supersession_are_persisted_with_revision_guard()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfRoeRepository(context);
        var engagementId = Guid.NewGuid();
        var version1 = NewDraft(engagementId, version: 1);
        var version2 = NewDraft(engagementId, version: 2, amendsVersion: 1);
        await repository.AddAsync(version1);
        await repository.AddAsync(version2);

        var current1 = await repository.FindAsync("tenant-a", version1.EngagementId, 1);
        current1!.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr-1");
        await repository.SaveAsync(current1, expectedRevision: 0);

        var approved = await repository.FindCurrentApprovedAsync("tenant-a", version1.EngagementId);
        Assert.Equal(1, approved!.Version);
        Assert.Equal("reviewer-1", approved.ApprovedBy);

        var current2 = await repository.FindAsync("tenant-a", version2.EngagementId, 2);
        current2!.Approve("reviewer-2", AuditActorCategory.Human, Now, "corr-2");
        await repository.SaveAsync(current2, expectedRevision: 0);

        var stored1 = await repository.FindAsync("tenant-a", version1.EngagementId, 1);
        stored1!.Supersede();
        await repository.SaveAsync(stored1, expectedRevision: 1);

        var current = await repository.FindCurrentApprovedAsync("tenant-a", version1.EngagementId);
        Assert.Equal(2, current!.Version);
        Assert.Equal(RoeStatus.Superseded, (await repository.FindAsync("tenant-a", version1.EngagementId, 1))!.Status);
    }

    [Fact]
    public async Task Concurrent_revision_update_is_rejected()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfRoeRepository(context);
        var roe = NewDraft(Guid.NewGuid(), version: 1);
        await repository.AddAsync(roe);

        await using var firstContext = PostgresFixture.CreateDbContext(connectionString);
        await using var secondContext = PostgresFixture.CreateDbContext(connectionString);
        var first = await new EfRoeRepository(firstContext).FindAsync("tenant-a", roe.EngagementId, 1);
        var second = await new EfRoeRepository(secondContext).FindAsync("tenant-a", roe.EngagementId, 1);

        first!.Approve("reviewer-1", AuditActorCategory.Human, Now, "corr-1");
        second!.Approve("reviewer-2", AuditActorCategory.Human, Now, "corr-2");

        await new EfRoeRepository(firstContext).SaveAsync(first, expectedRevision: 0);

        await Assert.ThrowsAsync<RoeConcurrencyException>(
            () => new EfRoeRepository(secondContext).SaveAsync(second, expectedRevision: 0));
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }

    private static RulesOfEngagement NewDraft(Guid engagementId, int version, int? amendsVersion = null) =>
        RulesOfEngagement.CreateDraft(
            "tenant-a",
            engagementId,
            version,
            amendsVersion,
            "Example Customer Security",
            new string('a', 64),
            "signature-id=123",
            Now.AddHours(-1),
            Now.AddHours(2),
            "UTC",
            [
                ScopeRule.Create(ScopeListKind.Allow, "app.lab.example", PortRange.Create(443, 443)),
                ScopeRule.Create(ScopeListKind.Allow, "*.lab.example")
            ],
            [ScopeRule.Create(ScopeListKind.Deny, "admin.lab.example")],
            [ActionClass.Passive, ActionClass.ActiveRead, ActionClass.Destructive],
            [RateLimit.Create("actions", 30, TimeSpan.FromMinutes(1))],
            "human-1",
            Now,
            Guid.NewGuid());
}