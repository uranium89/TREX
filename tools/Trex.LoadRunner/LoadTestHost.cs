using System.Data;
using System.Globalization;
using System.Security.Cryptography;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Testcontainers.PostgreSql;

using Trex.Infrastructure.Evidence;
using Trex.Infrastructure.Persistence;

namespace Trex.LoadRunner;

/// <summary>
/// Hosts the real API against a disposable PostgreSQL container. All model/target traffic is
/// replaced by deterministic fixtures; no external provider or assessment target is contacted.
/// </summary>
public sealed class LoadTestHost : IAsyncDisposable
{
    private readonly PostgreSqlContainer _container;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _operatorClient;
    private readonly HttpClient _reviewerClient;

    private LoadTestHost(
        string tenantId,
        PostgreSqlContainer container,
        WebApplicationFactory<Program> factory,
        HttpClient operatorClient,
        HttpClient reviewerClient)
    {
        TenantId = tenantId;
        _container = container;
        _factory = factory;
        _operatorClient = operatorClient;
        _reviewerClient = reviewerClient;
    }

    public string TenantId { get; }

    public string OperatorActor { get; } = "load-operator";

    public string ReviewerActor { get; } = "load-reviewer";

    public HttpClient OperatorClient => _operatorClient;

    public HttpClient ReviewerClient => _reviewerClient;

    public IServiceProvider Services => _factory.Services;

    public static async Task<LoadTestHost> StartAsync(CancellationToken cancellationToken = default)
    {
        var container = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("trex_load_tests")
            .WithUsername("trex")
            .WithPassword(Guid.NewGuid().ToString("N"))
            .Build();
        await container.StartAsync(cancellationToken).ConfigureAwait(false);

        var evidenceKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseContentRoot(FindApiContentRoot());
            builder.UseSetting("ConnectionStrings:Trex", container.GetConnectionString());
            builder.UseSetting("Database:AutoMigrate", "true");
            builder.UseSetting("Auth:AllowHeaderFallback", "true");
            builder.UseSetting("Observability:UseConsoleLogging", "false");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Trex"] = container.GetConnectionString(),
                    ["Database:AutoMigrate"] = "true",
                    ["Auth:AllowHeaderFallback"] = "true",
                    ["Observability:UseConsoleLogging"] = "false"
                });
            });
            builder.ConfigureTestServices(services =>
            {
                services.AddTrexEvidence(new EvidenceServiceOptions
                {
                    Encryption = new EvidenceEncryptionOptions
                    {
                        KeyId = "load-test-v1",
                        Base64Key = evidenceKey
                    }
                });
            });
        });

        var tenant = $"tenant-load-{Guid.NewGuid():N}";
        var operatorClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        operatorClient.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", "load-operator");
        operatorClient.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenant);

        var reviewerClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        reviewerClient.DefaultRequestHeaders.TryAddWithoutValidation("X-Actor-Id", "load-reviewer");
        reviewerClient.DefaultRequestHeaders.TryAddWithoutValidation("X-Tenant-Id", tenant);

        var host = new LoadTestHost(tenant, container, factory, operatorClient, reviewerClient);
        return host;
    }

    private static string FindApiContentRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "Trex.Api");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    public async Task<int> CountDatabaseConnectionsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TrexDbContext>();
        var connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database()";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    public async ValueTask DisposeAsync()
    {
        _operatorClient.Dispose();
        _reviewerClient.Dispose();
        await _factory.DisposeAsync().ConfigureAwait(false);
        await _container.DisposeAsync().ConfigureAwait(false);
    }
}