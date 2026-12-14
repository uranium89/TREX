using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Mcp;
using Trex.Application.Mcp.Resources;
using Trex.Application.Mcp.Tools;

namespace Trex.Infrastructure.Mcp;

/// <summary>Composition for the MCP server protocol and its governed tool/resource sets.</summary>
public static class McpServiceCollectionExtensions
{
    public static IServiceCollection AddTrexMcp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<McpServerService>();
        services.AddScoped<IMcpToolSet, McpToolSet>();
        services.AddScoped<IMcpResourceSet, GovernanceResources>();

        services.AddScoped<IMcpTool, ListEngagementsTool>();
        services.AddScoped<IMcpTool, GetEngagementTool>();
        services.AddScoped<IMcpTool, ListFindingsTool>();
        services.AddScoped<IMcpTool, GetFindingTool>();
        services.AddScoped<IMcpTool, SearchAssetsTool>();
        services.AddScoped<IMcpTool, ListApprovalsTool>();
        services.AddScoped<IMcpTool, PendingApprovalsTool>();
        services.AddScoped<IMcpTool, ListAuditTool>();
        services.AddScoped<IMcpTool, GetEngagementContextTool>();
        services.AddScoped<IMcpTool, ListEngagementToolsTool>();
        services.AddScoped<IMcpTool, ListTrafficTool>();
        services.AddScoped<IMcpTool, RunToolTool>();
        services.AddScoped<IMcpTool, TransitionEngagementTool>();

        return services;
    }
}