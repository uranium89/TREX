using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Llm;

namespace Trex.Infrastructure.Llm;

/// <summary>Composition for token/turn budget enforcement.</summary>
public static class BudgetServiceCollectionExtensions
{
    public static IServiceCollection AddTrexBudgets(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IBudgetPolicyRepository, EfBudgetPolicyRepository>();
        services.AddScoped<IBudgetAccountingStore, EfBudgetAccountingStore>();
        services.AddScoped<BudgetService>();
        services.AddScoped<BudgetedLlmGateway>();
        return services;
    }
}