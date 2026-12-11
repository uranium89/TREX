using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Domain.Engagements;
using Trex.Infrastructure.Engagements;

namespace Trex.Infrastructure.Tests.Identity;

[Collection(PostgresTestGroup.Name)]
public sealed class TenantIsolationTests(PostgresFixture fixture)
{
    [Fact]
    public void Tenant_guard_fails_closed_without_context_and_on_mismatch()
    {
        var context = new TenantContext();
        try
        {
            Assert.Throws<TenantIsolationException>(
                () => TenantGuard.Ensure(context, "tenant-a"));

            context.SetTenant("tenant-a");
            Assert.Throws<TenantIsolationException>(
                () => TenantGuard.Ensure(context, "tenant-b"));
            TenantGuard.Ensure(context, "tenant-a");
            TenantGuard.Ensure(null, "any-tenant");
        }
        finally
        {
            context.Clear();
        }
    }

    [Fact]
    public async Task Ef_filters_hide_other_tenants_and_guessed_ids()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        var idA = Guid.NewGuid();
        var idB = Guid.NewGuid();

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            context.Engagements.Add(NewEngagement("tenant-a", idA));
            context.Engagements.Add(NewEngagement("tenant-b", idB));
            await context.SaveChangesAsync();
        }

        var tenant = new TenantContext();
        try
        {
            tenant.SetTenant("tenant-a");
            await using var context = PostgresFixture.CreateDbContext(connectionString);

            var visible = await context.Engagements.Select(item => item.TenantId).ToListAsync();
            Assert.Equal(["tenant-a"], visible);
            Assert.NotNull(await context.Engagements.FindAsync("tenant-a", idA));
            Assert.Null(await context.Engagements.FindAsync("tenant-a", idB));

            var repository = new EfEngagementRepository(context);
            Assert.NotNull(await repository.FindAsync("tenant-a", idA));
            Assert.Null(await repository.FindAsync("tenant-a", idB));
            Assert.Null(await repository.FindAsync("tenant-b", idA));
        }
        finally
        {
            tenant.Clear();
        }

        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            Assert.Equal(2, await context.Engagements.CountAsync());
        }
    }

    private static EngagementRecord NewEngagement(string tenant, Guid id) => new()
    {
        TenantId = tenant,
        Id = id,
        Name = "engagement",
        State = EngagementState.Draft,
        CreatedAtUtc = DateTimeOffset.UtcNow,
        UpdatedAtUtc = DateTimeOffset.UtcNow,
        CreatedBy = "creator",
        Version = 1
    };

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }
}