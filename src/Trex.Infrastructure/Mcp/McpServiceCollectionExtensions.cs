using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Mcp;

namespace Trex.Infrastructure.Mcp;

/// <summary>Composition for the MCP server protocol. Tool/resource providers are empty until M10 follow-ups.</summary>
public static class McpServiceCollectionExtensions
{
    public static IServiceCollection AddTrexMcp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<McpServerService>();
        services.AddScoped<IMcpToolSet, EmptyMcpToolSet>();
        services.AddScoped<IMcpResourceSet, EmptyMcpResourceSet>();
        return services;
    }
}