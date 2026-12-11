using Microsoft.EntityFrameworkCore;

using Trex.Infrastructure.Audit;
using Trex.Infrastructure.Engagements;

namespace Trex.Infrastructure.Persistence;

/// <summary>
/// Baseline persistence context. Product aggregates and tenant query filters are added in
/// later milestones; see docs/adr/0002-persistence-baseline.md.
/// </summary>
public sealed class TrexDbContext(DbContextOptions<TrexDbContext> options) : DbContext(options)
{
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    public DbSet<AuditEntryRecord> AuditEntries => Set<AuditEntryRecord>();

    public DbSet<EngagementRecord> Engagements => Set<EngagementRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        ConfigureAuditEntries(modelBuilder);
        ConfigureEngagements(modelBuilder);

        var setting = modelBuilder.Entity<SystemSetting>();
        setting.ToTable("system_settings");
        setting.HasKey(item => new { item.TenantId, item.Key });
        setting.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        setting.Property(item => item.Key)
            .HasColumnName("key")
            .HasMaxLength(200);
        setting.Property(item => item.Value)
            .HasColumnName("value")
            .HasMaxLength(4000);
        setting.Property(item => item.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");
        setting.HasIndex(item => item.Key)
            .HasDatabaseName("ix_system_settings_key");
    }

    private static void ConfigureEngagements(ModelBuilder modelBuilder)
    {
        var engagement = modelBuilder.Entity<EngagementRecord>();
        engagement.ToTable("engagements");
        engagement.HasKey(item => new { item.TenantId, item.Id });
        engagement.Property(item => item.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        engagement.Property(item => item.Id)
            .HasColumnName("id");
        engagement.Property(item => item.Name)
            .HasColumnName("name")
            .HasMaxLength(200);
        engagement.Property(item => item.State)
            .HasColumnName("state")
            .HasConversion<string>()
            .HasMaxLength(30);
        engagement.Property(item => item.CreatedAtUtc)
            .HasColumnName("created_at_utc");
        engagement.Property(item => item.UpdatedAtUtc)
            .HasColumnName("updated_at_utc");
        engagement.Property(item => item.CreatedBy)
            .HasColumnName("created_by")
            .HasMaxLength(200);
        engagement.Property(item => item.Version)
            .HasColumnName("version")
            .IsConcurrencyToken();
        engagement.HasIndex(item => new { item.TenantId, item.State })
            .HasDatabaseName("ix_engagements_tenant_state");
    }

    private static void ConfigureAuditEntries(ModelBuilder modelBuilder)
    {
        var audit = modelBuilder.Entity<AuditEntryRecord>();
        audit.ToTable("audit_entries");
        audit.HasKey(entry => new { entry.TenantId, entry.Sequence });
        audit.Property(entry => entry.TenantId)
            .HasColumnName("tenant_id")
            .HasMaxLength(64);
        audit.Property(entry => entry.Sequence)
            .HasColumnName("sequence");
        audit.Property(entry => entry.EngagementId)
            .HasColumnName("engagement_id")
            .HasMaxLength(100);
        audit.Property(entry => entry.ActorId)
            .HasColumnName("actor_id")
            .HasMaxLength(200);
        audit.Property(entry => entry.ActorCategory)
            .HasColumnName("actor_category")
            .HasConversion<string>()
            .HasMaxLength(20);
        audit.Property(entry => entry.Action)
            .HasColumnName("action")
            .HasMaxLength(200);
        audit.Property(entry => entry.OccurredAtUtc)
            .HasColumnName("occurred_at_utc");
        audit.Property(entry => entry.CorrelationId)
            .HasColumnName("correlation_id")
            .HasMaxLength(200);
        audit.Property(entry => entry.Outcome)
            .HasColumnName("outcome")
            .HasConversion<string>()
            .HasMaxLength(20);
        audit.Property(entry => entry.Reason)
            .HasColumnName("reason")
            .HasMaxLength(2000);
        audit.Property(entry => entry.PreviousHash)
            .HasColumnName("previous_hash")
            .HasMaxLength(64);
        audit.Property(entry => entry.EntryHash)
            .HasColumnName("entry_hash")
            .HasMaxLength(64);
        audit.HasIndex(entry => entry.EngagementId)
            .HasDatabaseName("ix_audit_entries_engagement");
        audit.HasIndex(entry => new { entry.TenantId, entry.EntryHash })
            .IsUnique()
            .HasDatabaseName("ux_audit_entries_tenant_hash");
    }
}