using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Engagements;

namespace Trex.Infrastructure.Engagements;

/// <summary>Composition helpers for engagement governance services.</summary>
public static class EngagementServiceCollectionExtensions
{
    public static IServiceCollection AddTrexEngagements(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IEngagementRepository, EfEngagementRepository>();
        services.AddScoped<EngagementService>();
        return services;
    }
}