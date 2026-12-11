using System.Net;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

using Trex.Infrastructure.Observability;

namespace Trex.Observability.Tests;

public sealed class ApiObservabilityTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ApiObservabilityTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Trex", "Host=127.0.0.1;Database=trex_unused;Username=trex");
            builder.UseSetting("Database:AutoMigrate", "false");
            builder.UseSetting("Observability:UseConsoleExporters", "false");
            builder.UseSetting("Observability:UseConsoleLogging", "true");
        });
    }

    [Fact]
    public async Task Health_endpoint_is_available_with_observability_baseline()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void Redacting_console_formatter_is_configured()
    {
        using var scope = _factory.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<RedactingLogProcessor>());

        var options = scope.ServiceProvider
            .GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>();

        Assert.Equal(RedactingJsonConsoleFormatter.FormatterName, options.CurrentValue.FormatterName);
    }
}