using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Tools;

namespace Trex.Infrastructure.Tools;

/// <summary>Composition for MCP/tool registry. Sandbox/evidence adapters are supplied by M3/M4.</summary>
public static class ToolServiceCollectionExtensions
{
    public static IServiceCollection AddTrexTools(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(60) });
        services.AddSingleton<IMcpClient, HttpMcpClient>();
        services.AddScoped<IToolRegistryRepository, EfToolRegistryRepository>();
        services.AddScoped<ToolRegistryService>();
        services.AddScoped<IToolExecutionSandbox, UnconfiguredToolSandbox>();
        services.AddScoped<IToolEvidenceCapture, UnconfiguredEvidenceCapture>();
        services.AddScoped<GovernedToolDispatcher>();
        services.AddScoped<IGovernedToolDispatcher>(sp => sp.GetRequiredService<GovernedToolDispatcher>());
        return services;
    }
}

/// <summary>Fail closed until M3 supplies an isolated sandbox adapter.</summary>
public sealed class UnconfiguredToolSandbox : IToolExecutionSandbox
{
    public Task<ToolExecutionResult> ExecuteAsync(
        Domain.Tools.ToolDefinition tool,
        System.Text.Json.JsonElement arguments,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No tool sandbox adapter is configured.");
}

/// <summary>Fail closed until M4 supplies the evidence capture adapter.</summary>
public sealed class UnconfiguredEvidenceCapture : IToolEvidenceCapture
{
    public Task<string> CaptureAsync(
        ToolExecutionEvidence evidence,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("No tool evidence capture adapter is configured.");
}