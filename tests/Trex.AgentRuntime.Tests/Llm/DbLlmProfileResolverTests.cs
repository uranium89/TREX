using System.Text.Json;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

using Testcontainers.PostgreSql;

using Trex.Application.Llm;
using Trex.Infrastructure.Llm;
using Trex.Infrastructure.Persistence;

namespace Trex.AgentRuntime.Tests.Llm;

public sealed class LlmProfileDatabaseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("trex_llm_profile_tests")
        .WithUsername("trex")
        .WithPassword(Guid.NewGuid().ToString("N"))
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition(Name)]
public sealed class LlmProfileDatabaseGroup : ICollectionFixture<LlmProfileDatabaseFixture>
{
    public const string Name = "llm-profile-db";
}

[Collection(LlmProfileDatabaseGroup.Name)]
public sealed class DbLlmProfileResolverTests(LlmProfileDatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
    private readonly EphemeralDataProtectionProvider _protection = new();
    private readonly Guid _engagementId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    [Fact]
    public async Task Engagement_bound_profiles_are_preferred_over_the_tenant_default()
    {
        await using var db = await FreshDatabaseAsync();
        var tenant = NewTenant();
        var bound = Profile(tenant, "bound", "OpenAi", protectedKey: "sk-bound");
        var fallback = Profile(tenant, "fallback", "OpenAi", activeDefault: true);
        db.LlmProfiles.AddRange(bound, fallback);
        db.EngagementLlmProfiles.Add(new EngagementLlmProfileRecord
        {
            TenantId = tenant,
            EngagementId = _engagementId,
            ProfileIdsJson = JsonSerializer.Serialize(new[] { bound.Id })
        });
        await db.SaveChangesAsync();
        var resolver = Resolver(db);

        var boundResult = await resolver.ResolveForEngagementAsync(tenant, _engagementId);
        var defaultResult = await resolver.ResolveForEngagementAsync(tenant, null);

        Assert.Equal("bound", Assert.Single(boundResult).Name);
        Assert.Equal("fallback", Assert.Single(defaultResult).Name);
    }

    [Fact]
    public async Task Keys_are_unprotected_for_providers_and_null_for_pi()
    {
        await using var db = await FreshDatabaseAsync();
        var tenant = NewTenant();
        var openAi = Profile(tenant, "openai", "OpenAi", protectedKey: "sk-secret");
        var pi = Profile(tenant, "pi", "Pi", protectedKey: null);
        db.LlmProfiles.AddRange(openAi, pi);
        db.EngagementLlmProfiles.Add(new EngagementLlmProfileRecord
        {
            TenantId = tenant,
            EngagementId = _engagementId,
            ProfileIdsJson = JsonSerializer.Serialize(new[] { openAi.Id, pi.Id })
        });
        await db.SaveChangesAsync();
        var resolver = Resolver(db);

        var resolved = await resolver.ResolveForEngagementAsync(tenant, _engagementId);

        Assert.Equal("sk-secret", resolved[0].ApiKey);
        Assert.False(resolved[0].IsPiHarness);
        Assert.Null(resolved[1].ApiKey);
        Assert.True(resolved[1].IsPiHarness);
        Assert.Equal("auto", resolved[1].ThinkingMode);
    }

    [Fact]
    public async Task Profiles_are_isolated_by_tenant()
    {
        await using var db = await FreshDatabaseAsync();
        var tenantA = NewTenant();
        var tenantB = NewTenant();
        db.LlmProfiles.AddRange(
            Profile(tenantA, "a", "OpenAi", activeDefault: true),
            Profile(tenantB, "b", "OpenAi", activeDefault: true));
        await db.SaveChangesAsync();
        var resolver = Resolver(db);

        var resolved = await resolver.ResolveForEngagementAsync(tenantA, _engagementId);

        Assert.Equal("a", Assert.Single(resolved).Name);
    }

    [Fact]
    public async Task Circuit_tripped_profiles_are_skipped()
    {
        await using var db = await FreshDatabaseAsync();
        var tenant = NewTenant();
        db.LlmProfiles.AddRange(
            Profile(tenant, "tripped", "OpenAi", activeDefault: true, trippedUntil: Now.AddMinutes(5)),
            Profile(tenant, "healthy", "OpenAi", priority: 5));
        await db.SaveChangesAsync();
        var resolver = Resolver(db);

        var resolved = await resolver.ResolveForEngagementAsync(tenant, null);

        Assert.Empty(resolved);
    }

    private async Task<TrexDbContext> FreshDatabaseAsync()
    {
        var options = new DbContextOptionsBuilder<TrexDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .Options;
        var db = new TrexDbContext(options);
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    private DbLlmProfileResolver Resolver(TrexDbContext db) =>
        new(db, _protection, new FixedTimeProvider(Now));

    private LlmProfileRecord Profile(
        string tenant,
        string name,
        string providerKind,
        string? protectedKey = null,
        bool activeDefault = false,
        int priority = 0,
        DateTimeOffset? trippedUntil = null) => new()
        {
            Id = Guid.NewGuid(),
            TenantId = tenant,
            Name = name,
            ProviderKind = providerKind,
            ModelId = providerKind == "Pi" ? string.Empty : "gpt-test",
            ProtectedApiKey = protectedKey is null
                ? null
                : _protection.CreateProtector("trex.llm.profile-keys.v1").Protect(protectedKey),
            KeySuffix = protectedKey is null ? string.Empty : protectedKey[^4..],
            RequestsPerMinute = 60,
            RequestsPerSecond = 1,
            Priority = priority,
            ThinkingMode = string.Empty,
            IsActiveDefault = activeDefault,
            CircuitTrippedUntilUtc = trippedUntil,
            CreatedAtUtc = Now,
            UpdatedAtUtc = Now
        };

    private static string NewTenant() => $"tenant-{Guid.NewGuid():N}";

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}