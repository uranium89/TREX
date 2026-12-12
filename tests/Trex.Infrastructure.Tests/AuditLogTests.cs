using Microsoft.EntityFrameworkCore;

using Npgsql;

using Trex.Application.Audit;
using Trex.Application.Identity;
using Trex.Domain.Audit;
using Trex.Domain.Governance;
using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Tests;

[Collection(PostgresTestGroup.Name)]
public sealed class AuditLogTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Appends_are_chained_and_verify()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var log = new EfAuditLog(context);

        var first = await log.AppendAsync(Draft("eng-1", "first"));
        var second = await log.AppendAsync(Draft("eng-1", "second"));

        Assert.Equal(1, first.Sequence);
        Assert.Equal(AuditHashChain.GenesisHash, first.PreviousHash);
        Assert.Equal(2, second.Sequence);
        Assert.Equal(first.EntryHash, second.PreviousHash);

        var verification = await log.VerifyAsync("tenant-a");
        Assert.True(verification.IsValid, verification.Reason);
        Assert.Equal(2, verification.VerifiedCount);
    }

    [Fact]
    public async Task Global_stop_audit_chain_is_visible_with_a_tenant_filter_active()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        TenantFilterState.TenantId = "tenant-a";
        try
        {
            await using var context = PostgresFixture.CreateDbContext(connectionString);
            var log = new EfAuditLog(context);

            var first = await log.AppendAsync(DraftForTenant(StopState.GlobalTenantId, "eng-global", "global-1"));
            var second = await log.AppendAsync(DraftForTenant(StopState.GlobalTenantId, "eng-global", "global-2"));

            Assert.Equal(1, first.Sequence);
            Assert.Equal(2, second.Sequence);
            Assert.Equal(first.EntryHash, second.PreviousHash);
        }
        finally
        {
            TenantFilterState.TenantId = null;
        }
    }

    [Fact]
    public async Task High_precision_timestamps_verify_after_database_round_trip()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using (var context = PostgresFixture.CreateDbContext(connectionString))
        {
            var log = new EfAuditLog(context);
            await log.AppendAsync(Draft("eng-1", "high precision") with
            {
                OccurredAtUtc = DateTimeOffset.UtcNow
            });
        }

        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var verification = await new EfAuditLog(verifyContext).VerifyAsync("tenant-a");
        Assert.True(verification.IsValid, verification.Reason);
        Assert.Equal(1, verification.VerifiedCount);
    }

    [Fact]
    public async Task Read_can_filter_by_engagement()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var log = new EfAuditLog(context);

        await log.AppendAsync(Draft("eng-1", "one"));
        await log.AppendAsync(Draft("eng-2", "two"));

        var scoped = await log.ReadAsync("tenant-a", "eng-2");

        var entry = Assert.Single(scoped);
        Assert.Equal("eng-2", entry.EngagementId);
        Assert.Equal(2, entry.Sequence);
    }

    [Fact]
    public async Task Concurrent_appends_cannot_fork_the_chain()
    {
        var connectionString = await CreateMigratedDatabaseAsync();

        const int writers = 10;
        var tasks = Enumerable.Range(0, writers).Select(async index =>
        {
            await using var context = PostgresFixture.CreateDbContext(connectionString);
            var log = new EfAuditLog(context);
            return await log.AppendAsync(Draft("eng-1", $"writer-{index}"));
        });

        var appended = await Task.WhenAll(tasks);

        Assert.Equal(writers, appended.Select(entry => entry.Sequence).Distinct().Count());
        await using var verifyContext = PostgresFixture.CreateDbContext(connectionString);
        var verification = await new EfAuditLog(verifyContext).VerifyAsync("tenant-a");
        Assert.True(verification.IsValid, verification.Reason);
        Assert.Equal(writers, verification.VerifiedCount);
    }

    [Fact]
    public async Task Database_rejects_update_and_delete()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var log = new EfAuditLog(context);
        await log.AppendAsync(Draft("eng-1", "immutable"));

        var update = await Assert.ThrowsAsync<PostgresException>(() =>
            context.Database.ExecuteSqlRawAsync(
                "UPDATE audit_entries SET reason = 'changed' WHERE tenant_id = 'tenant-a'"));
        Assert.Contains("append-only", update.MessageText, StringComparison.OrdinalIgnoreCase);

        var delete = await Assert.ThrowsAsync<PostgresException>(() =>
            context.Database.ExecuteSqlRawAsync(
                "DELETE FROM audit_entries WHERE tenant_id = 'tenant-a'"));
        Assert.Contains("append-only", delete.MessageText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Verification_detects_tampering_even_if_the_trigger_is_disabled()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var log = new EfAuditLog(context);
        await log.AppendAsync(Draft("eng-1", "original"));
        await log.AppendAsync(Draft("eng-1", "second"));

        await context.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE audit_entries DISABLE TRIGGER trex_audit_entries_no_mutation;
            UPDATE audit_entries SET reason = 'rewritten' WHERE tenant_id = 'tenant-a' AND sequence = 1;
            ALTER TABLE audit_entries ENABLE TRIGGER trex_audit_entries_no_mutation;
            """);

        var verification = await log.VerifyAsync("tenant-a");

        Assert.False(verification.IsValid);
        Assert.Equal(1, verification.InvalidSequence);
    }

    [Fact]
    public async Task Deleted_entry_is_detected_as_a_sequence_gap()
    {
        var connectionString = await CreateMigratedDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        var log = new EfAuditLog(context);
        await log.AppendAsync(Draft("eng-1", "one"));
        await log.AppendAsync(Draft("eng-1", "two"));
        await log.AppendAsync(Draft("eng-1", "three"));

        await context.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE audit_entries DISABLE TRIGGER trex_audit_entries_no_mutation;
            DELETE FROM audit_entries WHERE tenant_id = 'tenant-a' AND sequence = 2;
            ALTER TABLE audit_entries ENABLE TRIGGER trex_audit_entries_no_mutation;
            """);

        var verification = await log.VerifyAsync("tenant-a");

        Assert.False(verification.IsValid);
        Assert.Equal(3, verification.InvalidSequence);
    }

    private async Task<string> CreateMigratedDatabaseAsync()
    {
        var connectionString = await fixture.CreateDatabaseAsync();
        await using var context = PostgresFixture.CreateDbContext(connectionString);
        await context.Database.MigrateAsync();
        return connectionString;
    }

    private static AuditEntryDraft Draft(string engagementId, string reason) =>
        DraftForTenant("tenant-a", engagementId, reason);

    private static AuditEntryDraft DraftForTenant(string tenantId, string engagementId, string reason) => new()
    {
        TenantId = tenantId,
        EngagementId = engagementId,
        ActorId = "human-1",
        ActorCategory = AuditActorCategory.Human,
        Action = "engagement.transition",
        OccurredAtUtc = Now,
        CorrelationId = Guid.NewGuid().ToString("N"),
        Outcome = AuditOutcome.Recorded,
        Reason = reason
    };
}