using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Agent;

namespace Trex.Infrastructure.Agent;

/// <summary>Composition for durable planner state.</summary>
public static class AgentRuntimeServiceCollectionExtensions
{
    public static IServiceCollection AddTrexAgentRuntime(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IPlanRepository, EfPlanRepository>();
        services.AddScoped<PlannerService>();
        return services;
    }
}