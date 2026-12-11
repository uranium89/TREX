using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Retention;

namespace Trex.Infrastructure.Retention;

public static class RetentionServiceCollectionExtensions
{
    public static IServiceCollection AddTrexRetention(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IRetentionStore, EfRetentionStore>();
        services.AddScoped<RetentionService>();
        return services;
    }
}