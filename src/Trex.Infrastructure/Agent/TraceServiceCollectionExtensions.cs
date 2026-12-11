using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Agent;

namespace Trex.Infrastructure.Agent;

/// <summary>Composition for bounded execution traces.</summary>
public static class TraceServiceCollectionExtensions
{
    public static IServiceCollection AddTrexTraces(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(new TraceOptions());
        services.AddScoped<ITraceRepository, EfTraceRepository>();
        services.AddScoped<TraceService>();
        return services;
    }
}