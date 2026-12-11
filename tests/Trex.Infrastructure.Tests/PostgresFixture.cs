using Microsoft.EntityFrameworkCore;

using Npgsql;

using Testcontainers.PostgreSql;

using Trex.Infrastructure.Persistence;

namespace Trex.Infrastructure.Tests;

/// <summary>
/// Starts one disposable PostgreSQL instance for the integration-test collection and creates
/// an isolated database per test so migration tests never interfere with each other.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private static readonly string TestPassword = Guid.NewGuid().ToString("N");

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("trex_tests")
        .WithUsername("trex")
        .WithPassword(TestPassword)
        .Build();

    public async Task InitializeAsync()
    {
        await _container.StartAsync().ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync().ConfigureAwait(false);
    }

    public async Task<string> CreateDatabaseAsync()
    {
        var databaseName = $"trex_test_{Guid.NewGuid():N}";
        var adminConnectionString = _container.GetConnectionString();

        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{databaseName}\"";
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);

        return new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Database = databaseName
        }.ConnectionString;
    }

    public static TrexDbContext CreateDbContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<TrexDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new TrexDbContext(options);
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresTestGroup : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}