using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Audit;
using Trex.Application.Time;
using Trex.Infrastructure.Time;

namespace Trex.Infrastructure.Audit;

/// <summary>Composition helpers for the tamper-evident audit trail.</summary>
public static class AuditServiceCollectionExtensions
{
    public static IServiceCollection AddTrexAudit(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<IAuditLog, EfAuditLog>();
        services.AddScoped<AuditService>();
        return services;
    }
}