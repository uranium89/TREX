namespace Trex.Infrastructure.Persistence;

/// <summary>
/// Baseline database options. Keep these values in declarative configuration; never commit
/// connection strings or credentials.
/// </summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Apply pending migrations at startup. Disable for tools and some tests.</summary>
    public bool AutoMigrate { get; init; } = true;

    /// <summary>Maximum time to wait for the cross-process migration advisory lock.</summary>
    public int MigrationLockTimeoutSeconds { get; init; } = 30;
}