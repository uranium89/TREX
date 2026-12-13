using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Domain.Identity;
using Trex.Infrastructure.Identity;

namespace Trex.Infrastructure.Tests.Identity;

[Collection(PostgresTestGroup.Name)]
public sealed class AccountRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Account_round_trips_roles_status_and_lockout_fields()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        var repository = new EfAccountRepository(context);
        var account = Account.Create(
            "tenant-a",
            "Operator@Example.com",
            "Operator One",
            [TrexRole.Operator, TrexRole.Reviewer, TrexRole.Operator],
            "pbkdf2-sha256$210000$c2FsdA==$aGFzaA==",
            Now);
        account.RecordFailedLogin(1, TimeSpan.FromMinutes(15), Now);

        await repository.AddAsync(account);
        var loaded = await repository.FindAsync("tenant-a", account.Id);

        Assert.NotNull(loaded);
        Assert.Equal("operator@example.com", loaded.NormalizedEmail);
        Assert.Equal("Operator@Example.com", loaded.Email);
        Assert.Equal(2, loaded.Roles.Count);
        Assert.True(loaded.Roles.Contains(TrexRole.Operator));
        Assert.Equal(AccountStatus.Locked, loaded.Status);
        Assert.Equal(1, loaded.FailedLoginCount);
        Assert.NotNull(loaded.LockoutEndUtc);
        Assert.Equal(account.PasswordHash, loaded.PasswordHash);
    }

    [Fact]
    public async Task Duplicate_normalized_email_is_rejected_across_tenants()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        var repository = new EfAccountRepository(context);

        await repository.AddAsync(NewAccount("tenant-a", "shared@example.com"));
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            repository.AddAsync(NewAccount("tenant-b", "SHARED@example.com")));
    }

    [Fact]
    public async Task Email_lookup_ignores_tenant_filter_but_tenant_queries_do_not()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using (var seed = PostgresFixture.CreateDbContext(connectionString))
        {
            await seed.Database.MigrateAsync();
            await new EfAccountRepository(seed).AddAsync(NewAccount("tenant-a", "a@example.com"));
        }

        var tenant = new TenantContext();
        tenant.SetTenant("tenant-b");
        try
        {
            await using var context = PostgresFixture.CreateDbContext(connectionString);
            Assert.Empty(await context.Accounts.ToListAsync());
            var repository = new EfAccountRepository(context);
            Assert.Empty(await repository.ListAsync("tenant-b"));
            var emailLookup = await repository.FindByEmailAsync("a@example.com");
            Assert.NotNull(emailLookup);
            Assert.Equal("tenant-a", emailLookup.TenantId);
        }
        finally
        {
            tenant.Clear();
        }
    }

    [Fact]
    public async Task Stale_revision_save_is_rejected()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        var repository = new EfAccountRepository(context);
        var account = NewAccount("tenant-a", "revision@example.com");
        await repository.AddAsync(account);

        var first = await repository.FindAsync("tenant-a", account.Id)
            ?? throw new InvalidOperationException("seed missing");
        var second = await repository.FindAsync("tenant-a", account.Id)
            ?? throw new InvalidOperationException("seed missing");
        first.Disable(Now);
        await repository.SaveAsync(first, first.Revision - 1);

        second.Disable(Now.AddSeconds(1));
        await Assert.ThrowsAsync<AccountConcurrencyException>(() =>
            repository.SaveAsync(second, second.Revision - 1));
    }

    private static Account NewAccount(string tenantId, string email) =>
        Account.Create(
            tenantId,
            email,
            "Test Account",
            [TrexRole.Operator],
            "pbkdf2-sha256$210000$c2FsdA==$aGFzaA==",
            Now);
}