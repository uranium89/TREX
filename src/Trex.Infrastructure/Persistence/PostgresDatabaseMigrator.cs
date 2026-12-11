using System.Data.Common;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Trex.Infrastructure.Persistence;

/// <summary>Applies pending schema migrations exactly once across concurrent instances.</summary>
public interface IDatabaseMigrator
{
    Task MigrateAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// PostgreSQL implementation that serializes migration across processes with a
/// session-scoped advisory lock. The lock is released if the process exits unexpectedly.
/// </summary>
public sealed class PostgresDatabaseMigrator(
    TrexDbContext dbContext,
    DatabaseOptions options,
    ILogger<PostgresDatabaseMigrator> logger) : IDatabaseMigrator
{
    // Stable 64-bit key derived from "TREX" and "MIGR"; advisory locks are per database.
    internal const long AdvisoryLockKey = 0x54524558_4D494752;

    private static readonly Action<ILogger, long, Exception?> LogApplyingMigrations =
        LoggerMessage.Define<long>(
            LogLevel.Information,
            new EventId(1, "ApplyingDatabaseMigrations"),
            "Applying database migrations while holding advisory lock {LockKey}.");

    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var connection = dbContext.Database.GetDbConnection();
        await dbContext.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await AcquireLockAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                LogApplyingMigrations(logger, AdvisoryLockKey, null);
                await dbContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // Release even if migration fails; the connection is about to be closed.
                await ReleaseLockAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            await dbContext.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    private async Task AcquireLockAsync(CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromSeconds(Math.Max(1, options.MigrationLockTimeoutSeconds));
        var deadline = DateTimeOffset.UtcNow.Add(timeout);

        while (!await TryAcquireLockAsync(cancellationToken).ConfigureAwait(false))
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException(
                    $"Could not acquire the database migration advisory lock within {timeout}.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> TryAcquireLockAsync(CancellationToken cancellationToken)
    {
        var result = await ExecuteScalarAsync(
            "SELECT pg_try_advisory_lock(@lock_key)",
            cancellationToken).ConfigureAwait(false);

        return result is true;
    }

    private async Task ReleaseLockAsync(CancellationToken cancellationToken)
    {
        _ = await ExecuteScalarAsync(
            "SELECT pg_advisory_unlock(@lock_key)",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<object?> ExecuteScalarAsync(string sql, CancellationToken cancellationToken)
    {
        var connection = dbContext.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "lock_key";
        parameter.Value = AdvisoryLockKey;
        command.Parameters.Add(parameter);

        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}