using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Testcontainers.PostgreSql;

using Trex.Application.Identity;

namespace Trex.Api.Tests;

/// <summary>
/// Hosts the API against a disposable PostgreSQL container. Migrations run at host startup.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string TestKey = "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=";

    private readonly IReadOnlyDictionary<string, string>? _additionalSettings;

    public ApiFactory()
        : this(null)
    {
    }

    internal ApiFactory(IReadOnlyDictionary<string, string>? additionalSettings)
    {
        _additionalSettings = additionalSettings;
    }

    private readonly string _archiveRoot =
        Path.Combine(Path.GetTempPath(), "trex-api-tests", Guid.NewGuid().ToString("N"));

    public string WorkspaceRoot { get; } =
        Path.Combine(Path.GetTempPath(), "trex-api-workspace", Guid.NewGuid().ToString("N"));

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("trex_api_tests")
        .WithUsername("trex")
        .WithPassword(Guid.NewGuid().ToString("N"))
        .Build();

    public async Task InitializeAsync()
    {
        await _container.StartAsync().ConfigureAwait(false);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync().ConfigureAwait(false);
        await _container.DisposeAsync().ConfigureAwait(false);
        try
        {
            if (Directory.Exists(_archiveRoot))
            {
                Directory.Delete(_archiveRoot, recursive: true);
            }

            if (Directory.Exists(WorkspaceRoot))
            {
                Directory.Delete(WorkspaceRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of the disposable test archive root.
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Trex", _container.GetConnectionString());
        builder.UseSetting("Database:AutoMigrate", "true");
        builder.UseSetting("Auth:AllowHeaderFallback", "true");
        builder.UseSetting("Security:WrappingKeyBase64", TestKey);
        builder.UseSetting("Security:WrappingKeyId", "test-v1");
        builder.UseSetting("Evidence:EncryptionKeyBase64", TestKey);
        builder.UseSetting("Evidence:EncryptionKeyId", "test-evidence-v1");
        builder.UseSetting("Archive:RootDirectory", _archiveRoot);
        builder.UseSetting("Workspace:RootDirectory", WorkspaceRoot);
        if (_additionalSettings is not null)
        {
            foreach (var (key, value) in _additionalSettings)
            {
                builder.UseSetting(key, value);
            }
        }
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Trex"] = _container.GetConnectionString(),
                ["Database:AutoMigrate"] = "true",
                ["Auth:AllowHeaderFallback"] = "true",
                ["Security:WrappingKeyBase64"] = TestKey,
                ["Security:WrappingKeyId"] = "test-v1",
                ["Evidence:EncryptionKeyBase64"] = TestKey,
                ["Evidence:EncryptionKeyId"] = "test-evidence-v1",
                ["Archive:RootDirectory"] = _archiveRoot,
                ["Workspace:RootDirectory"] = WorkspaceRoot
            };
            if (_additionalSettings is not null)
            {
                foreach (var (key, value) in _additionalSettings)
                {
                    settings[key] = value;
                }
            }

            configuration.AddInMemoryCollection(settings);
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IOidcTokenValidator>();
            services.AddSingleton<IOidcTokenValidator, StubOidcTokenValidator>();
        });
    }
}

[CollectionDefinition(Name)]
public sealed class ApiTestGroup : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}