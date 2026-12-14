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
        services.AddScoped<IStopStateRepository, EfStopStateRepository>();
        services.AddScoped<IRateLimitStore, EfRateLimitStore>();
        services.AddScoped<RateLimitService>();
        services.AddSingleton<IWorkCancellationRegistry, InMemoryWorkCancellationRegistry>();
        services.AddScoped<KillSwitchService>();
        services.AddScoped<WorkGate>();
        services.AddScoped<IEngagementTemplateRepository, EfEngagementTemplateRepository>();
        services.AddScoped<TemplateService>();
        services.AddScoped<Trex.Application.Governance.Contracts.IDashboardQueryService,
            EfDashboardQueryService>();
        services.AddScoped<Trex.Application.Governance.Contracts.IEngagementWorkspaceService,
            EfEngagementWorkspaceService>();
        services.AddScoped<UrlEngagementSetupService>();
        return services;
    }
}