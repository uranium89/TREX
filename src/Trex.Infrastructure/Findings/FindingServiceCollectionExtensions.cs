using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Findings;

namespace Trex.Infrastructure.Findings;

public static class FindingServiceCollectionExtensions
{
    public static IServiceCollection AddTrexFindings(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IFindingRepository, EfFindingRepository>();
        services.AddScoped<FindingService>();
        services.AddScoped<FindingRetestService>();
        return services;
    }
}