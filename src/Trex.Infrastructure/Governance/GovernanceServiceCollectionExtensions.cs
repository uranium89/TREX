using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Governance;

namespace Trex.Infrastructure.Governance;

/// <summary>Composition helpers for Rules of Engagement governance.</summary>
public static class GovernanceServiceCollectionExtensions
{
    public static IServiceCollection AddTrexGovernance(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IRoeRepository, EfRoeRepository>();
        services.AddScoped<RoeService>();
        services.AddScoped<IActionPolicyRepository, EfActionPolicyRepository>();
        services.AddScoped<IApprovalRepository, EfApprovalRepository>();
        services.AddScoped<ActionPolicyService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<ActionPolicyEvaluator>();
        return services;
    }
}