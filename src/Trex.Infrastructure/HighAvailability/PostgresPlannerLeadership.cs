using System.Data.Common;

using Microsoft.Extensions.Configuration;

using Npgsql;

namespace Trex.Infrastructure.HighAvailability;

public interface IPlannerLeadership
{
    Task<bool> TryAcquireAsync(string owner, CancellationToken cancellationToken = default);

    Task ReleaseAsync(CancellationToken cancellationToken = default);

    bool IsHeld { get; }
}

/// <summary>
/// PostgreSQL advisory-lock planner leadership. Only one replica can hold the lock, so
/// duplicate planning/scheduling cannot occur across API/worker replicas. The lock is
/// released on dispose or connection loss.
/// </summary>
public sealed class PostgresPlannerLeadership : IPlannerLeadership, IAsyncDisposable
{
    private const long LockKey = 0x54524558504C414E; // "TREXPLAN"
    private readonly string _connectionString;
    private NpgsqlConnection? _connection;

    public PostgresPlannerLeadership(IConfiguration configuration)
        : this(configuration?.GetConnectionString("Trex")
            ?? throw new ArgumentException("ConnectionStrings:Trex is required.", nameof(configuration)))
    {
    }

    public PostgresPlannerLeadership(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _connectionString = connectionString;
    }

    public bool IsHeld => _connection is { State: System.Data.ConnectionState.Open };

    public async Task<bool> TryAcquireAsync(
        string owner,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (IsHeld)
        {
            return true;
        }

        var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT pg_try_advisory_lock(@key)";
        command.Parameters.AddWithValue("key", LockKey);
        var acquired = (bool)(await command.ExecuteScalarAsync(cancellationToken)
            .ConfigureAwait(false) ?? false);
        if (!acquired)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            return false;
        }

        _connection = connection;
        return true;
    }

    public async Task ReleaseAsync(CancellationToken cancellationToken = default)
    {
        var connection = _connection;
        if (connection is null)
        {
            return;
        }

        _connection = null;
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT pg_advisory_unlock(@key)";
            command.Parameters.AddWithValue("key", LockKey);
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await ReleaseAsync(CancellationToken.None).ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}