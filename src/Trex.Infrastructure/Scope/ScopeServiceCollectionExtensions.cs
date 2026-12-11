using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Scope;

namespace Trex.Infrastructure.Scope;

/// <summary>Composition helpers for the scope evaluation boundary.</summary>
public static class ScopeServiceCollectionExtensions
{
    public static IServiceCollection AddTrexScope(
        this IServiceCollection services,
        ScopeEvaluationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton((options ?? new ScopeEvaluationOptions()).Validate());
        services.AddSingleton<IScopeResolver, DnsScopeResolver>();
        services.AddScoped<ScopeEvaluator>();
        return services;
    }
}