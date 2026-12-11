using Microsoft.EntityFrameworkCore;

using Trex.Application.Engagements;
using Trex.Application.Governance;
using Trex.Domain.Audit;
using Trex.Domain.Engagements;
using Trex.Domain.Governance;
using Trex.Infrastructure.Engagements;
using Trex.Infrastructure.Governance;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class EngagementTemplateRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Template_round_trips_with_defaults_budget_and_tool_profiles()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfEngagementTemplateRepository(context);
        var template = NewTemplate();

        await repository.AddAsync(template);

        var found = await repository.FindAsync("tenant-a", template.Id);
        Assert.NotNull(found);
        Assert.Equal(template.Version, found.Version);
        Assert.Equal(ApprovalMode.RequireApproval, found.ActionPolicyDefaults[ActionClass.Destructive]);
        Assert.Equal(100, found.Budget!.MaxActions);
        Assert.Equal(50000, found.Budget.MaxTokens);
        Assert.Equal(["http-baseline", "tls-scan"], found.ToolProfiles);
        Assert.Equal("requests", found.RateLimits[0].Name);
        Assert.Single(await repository.ListAsync("tenant-a"));
        Assert.Empty(await repository.ListAsync("tenant-b"));
    }

    [Fact]
    public async Task Template_update_increments_version_and_guards_concurrency()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var repository = new EfEngagementTemplateRepository(context);
        var template = NewTemplate();
        await repository.AddAsync(template);

        var loaded = await repository.FindAsync("tenant-a", template.Id);
        var updated = loaded!.Update(
            "Updated template",
            loaded.ActionPolicyDefaults,
            null,
            [],
            ["http-baseline"],
            "human-2",
            Now.AddMinutes(1));
        await repository.SaveAsync(updated, expectedRevision: 0);

        var stored = await repository.FindAsync("tenant-a", template.Id);
        Assert.Equal(2, stored!.Version);
        Assert.Equal("Updated template", stored.Name);
        Assert.Null(stored.Budget);

        await Assert.ThrowsAsync<EngagementTemplateConcurrencyException>(
            () => repository.SaveAsync(updated, expectedRevision: 0));
    }

    [Fact]
    public async Task Engagement_records_the_exact_seeding_template_version()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var template = NewTemplate();
        var templateId = template.Id;

        var engagement = Engagement.Create(
            "tenant-a",
            "Seeded engagement",
            "human-1",
            AuditActorCategory.Human,
            Now,
            "corr",
            templateId: templateId,
            templateVersion: 3);

        await new EfEngagementRepository(context).AddAsync(engagement);

        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var stored = await new EfEngagementRepository(verifyContext)
            .FindAsync("tenant-a", engagement.Id);
        Assert.Equal(templateId, stored!.TemplateId);
        Assert.Equal(3, stored.TemplateVersion);
        Assert.Equal(EngagementState.Draft, stored.State);
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }

    private static EngagementTemplate NewTemplate() => EngagementTemplate.Create(
        "tenant-a",
        "Web app baseline",
        new Dictionary<ActionClass, ApprovalMode>
        {
            [ActionClass.Passive] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveRead] = ApprovalMode.AutoAllow,
            [ActionClass.ActiveIntrusive] = ApprovalMode.RequireApproval,
            [ActionClass.Destructive] = ApprovalMode.RequireApproval
        },
        TemplateBudget.Create(100, 50000, TimeSpan.FromHours(2)),
        [RateLimit.Create("requests", 30, TimeSpan.FromMinutes(1))],
        ["http-baseline", "tls-scan"],
        "human-1",
        Now);
}