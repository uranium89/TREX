using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class PostgresDatabaseMigratorTests(PostgresFixture fixture)
{
    private static readonly string[] ExpectedMigrations =
    [
        "20261211090639_InitialCreate",
        "20261211094820_AddAuditLog",
        "20261211095853_AddEngagements",
        "20261211100948_AddRulesOfEngagement",
        "20261211103205_AddActionPoliciesAndApprovals",
        "20261211104406_AddStopStates",
        "20261211105615_AddEngagementTemplates",
        "20261211114345_AddLlmProviderSelections",
        "20261211120016_AddTokenTurnBudgets",
        "20261211121318_AddAssetExplorationGraph",
        "20261211123921_AddToolRegistry",
        "20261211125533_AddPlannerPlansAndIntents",
        "20261211132834_AddExecutionTraces",
        "20261211135743_AddRateLimitCounters",
        "20261211162447_AddEvidence",
        "20261211164315_AddFindings",
        "20261211165758_AddFindingRetests",
        "20261211173949_AddBrowserCaptureSessions",
        "20261211175456_AddAuthSessions",
        "20261211182938_AddSecrets",
        "20261211184323_AddRetentionAndLegalHolds",
        "20261211185656_AddEngagementArchives",
        "20261211194728_AddTicketing",
        "20261211195646_AddSiemConfigurations",
        "20261211200602_AddWebhookSubscriptions",
        "20261212091450_AddEngagementWorkspace",
        "20261212104924_AddRecordedHttpFlows",
        "20261212110935_AddEngagementCredentials",
        "20261212114517_AddInterceptionRules",
        "20261212123428_AddChatConversations",
        "20261212132359_AddSystemRegistry",
        "20261212141423_AddLlmProfiles",
        "20261213000110_AddAccounts",
        "20261213005607_AddAccountResetTokens",
        "20261213025325_AddAgentCredentials",
        "20261214062138_AddEngagementTargetUrl"
    ];

    [Fact]
    public async Task Migration_creates_system_settings_schema_and_history()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var dbContext = PostgresFixture.CreateDbContext(connectionString);

        var migrator = CreateMigrator(dbContext);
        await migrator.MigrateAsync();

        var applied = await dbContext.Database.GetAppliedMigrationsAsync();
        Assert.Equal(ExpectedMigrations, applied.Order(StringComparer.Ordinal).ToArray());

        var columns = await dbContext.Database
            .SqlQueryRaw<string>(
                "SELECT column_name AS \"Value\" FROM information_schema.columns WHERE table_name = 'system_settings'")
            .ToListAsync();

        Assert.Equal(
            ["key", "tenant_id", "updated_at_utc", "value"],
            columns.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task Concurrent_migrations_apply_the_schema_exactly_once()
    {
        var connectionString = await fixture.CreateDatabaseAsync();

        var migrations = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            await using var dbContext = PostgresFixture.CreateDbContext(connectionString);
            await CreateMigrator(dbContext).MigrateAsync();
        }));

        await Task.WhenAll(migrations);

        await using var verificationContext = PostgresFixture.CreateDbContext(connectionString);
        var applied = await verificationContext.Database.GetAppliedMigrationsAsync();

        Assert.Equal(ExpectedMigrations, applied.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task Settings_round_trip_with_tenant_in_the_key()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var dbContext = PostgresFixture.CreateDbContext(connectionString);
        await CreateMigrator(dbContext).MigrateAsync();

        var timestamp = DateTimeOffset.UtcNow;
        dbContext.SystemSettings.AddRange(
            new SystemSetting("tenant-a", "theme", "dark", timestamp),
            new SystemSetting("tenant-b", "theme", "light", timestamp));
        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        var settings = await dbContext.SystemSettings
            .AsNoTracking()
            .OrderBy(setting => setting.TenantId)
            .ToListAsync();

        Assert.Collection(
            settings,
            setting =>
            {
                Assert.Equal("tenant-a", setting.TenantId);
                Assert.Equal("dark", setting.Value);
            },
            setting =>
            {
                Assert.Equal("tenant-b", setting.TenantId);
                Assert.Equal("light", setting.Value);
            });
    }

    [Fact]
    public async Task Duplicate_setting_for_the_same_tenant_is_rejected()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var dbContext = PostgresFixture.CreateDbContext(connectionString);
        await CreateMigrator(dbContext).MigrateAsync();

        var timestamp = DateTimeOffset.UtcNow;
        dbContext.SystemSettings.Add(new SystemSetting("tenant-a", "theme", "dark", timestamp));
        await dbContext.SaveChangesAsync();
        dbContext.ChangeTracker.Clear();

        dbContext.SystemSettings.Add(new SystemSetting("tenant-a", "theme", "light", timestamp));

        await Assert.ThrowsAsync<DbUpdateException>(() => dbContext.SaveChangesAsync());
    }

    private static PostgresDatabaseMigrator CreateMigrator(TrexDbContext dbContext)
        => new(
            dbContext,
            new DatabaseOptions
            {
                AutoMigrate = true,
                MigrationLockTimeoutSeconds = 30
            },
            NullLogger<PostgresDatabaseMigrator>.Instance);
}