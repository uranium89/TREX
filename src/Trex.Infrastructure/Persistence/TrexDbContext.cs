using Microsoft.EntityFrameworkCore;

namespace Trex.Infrastructure.Persistence;

/// <summary>
/// Baseline persistence context. Product aggregates and tenant query filters are added in
/// later milestones; see docs/adr/0002-persistence-baseline.md.
/// </summary>
public sealed class TrexDbContext(DbContextOptions<TrexDbContext> options) : DbContext(options)
{
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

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
}