using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Graph;

namespace Trex.Infrastructure.Graph;

/// <summary>Composition for the asset and exploration graph.</summary>
public static class GraphServiceCollectionExtensions
{
    public static IServiceCollection AddTrexGraph(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IGraphRepository, EfGraphRepository>();
        services.AddScoped<GraphService>();
        return services;
    }
}