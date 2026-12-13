using Microsoft.EntityFrameworkCore;

using Trex.Application.Identity;
using Trex.Infrastructure.Identity;

namespace Trex.Infrastructure.Tests.Identity;

[Collection(PostgresTestGroup.Name)]
public sealed class ApiKeyRepositoryTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly string SeedHash = new('a', 64);

    [Fact]
    public async Task Credential_round_trips_capabilities_and_metadata()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        var repository = new EfApiKeyRepository(context);
        var credential = Credential(
            "tenant-a",
            "scanner",
            new HashSet<Capability> { Capability.ReadEvidence, Capability.RunEngagement },
            SeedHash);

        await repository.AddAsync(credential);
        var loaded = await repository.FindByIdAsync("tenant-a", credential.Id);

        Assert.NotNull(loaded);
        Assert.Equal("scanner", loaded.Name);
        Assert.Equal(2, loaded.Capabilities.Count);
        Assert.Contains(Capability.ReadEvidence, loaded.Capabilities);
        Assert.Contains(Capability.RunEngagement, loaded.Capabilities);
        Assert.Equal(SeedHash, loaded.KeyHash);
        Assert.Equal("admin-1", loaded.CreatedBy);
    }

    [Fact]
    public async Task Find_by_hash_ignores_tenant_filter_but_tenant_queries_do_not()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        var credential = Credential("tenant-a", "scanner", seedHash: SeedHash);
        await using (var seed = PostgresFixture.CreateDbContext(connectionString))
        {
            await seed.Database.MigrateAsync();
            await new EfApiKeyRepository(seed).AddAsync(credential);
        }

        var tenant = new TenantContext();
        tenant.SetTenant("tenant-b");
        try
        {
            await using var context = PostgresFixture.CreateDbContext(connectionString);
            var repository = new EfApiKeyRepository(context);

            Assert.Empty(await repository.ListAsync("tenant-b"));
            Assert.Null(await repository.FindByIdAsync("tenant-b", credential.Id));
            var byHash = await repository.FindByHashAsync(SeedHash);
            Assert.NotNull(byHash);
            Assert.Equal("tenant-a", byHash.TenantId);
        }
        finally
        {
            tenant.Clear();
        }
    }

    [Fact]
    public async Task Save_updates_hash_and_revocation()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        var repository = new EfApiKeyRepository(context);
        var credential = Credential("tenant-a", "scanner", seedHash: SeedHash);
        await repository.AddAsync(credential);

        var newHash = new string('b', 64);
        await repository.SaveAsync(credential.Rotate(newHash, Now.AddMinutes(1)));
        var rotated = await repository.FindByIdAsync("tenant-a", credential.Id);
        Assert.NotNull(rotated);
        Assert.Equal(newHash, rotated.KeyHash);

        await repository.SaveAsync(rotated.Revoke(Now.AddMinutes(2)));
        var revoked = await repository.FindByIdAsync("tenant-a", credential.Id);
        Assert.NotNull(revoked);
        Assert.NotNull(revoked.RevokedAtUtc);
    }

    [Fact]
    public async Task Duplicate_key_hash_is_rejected()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        var repository = new EfApiKeyRepository(context);

        await repository.AddAsync(Credential("tenant-a", "one", seedHash: SeedHash));
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            repository.AddAsync(Credential("tenant-b", "two", seedHash: SeedHash)));
    }

    private static ApiKeyCredential Credential(
        string tenantId,
        string name,
        IReadOnlySet<Capability>? capabilities = null,
        string? seedHash = null) =>
        ApiKeyCredential.Create(
            tenantId,
            name,
            seedHash ?? SeedHash,
            capabilities ?? new HashSet<Capability> { Capability.ReadEvidence },
            null,
            "admin-1",
            Now);
}