using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Identity;

namespace Trex.Infrastructure.Identity;

public static class IdentityServiceCollectionExtensions
{
    public static IServiceCollection AddTrexIdentity(
        this IServiceCollection services,
        SessionOptions? sessionOptions = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<IAuthSessionStore, EfAuthSessionStore>();
        services.AddScoped<IAccountRepository, EfAccountRepository>();
        services.AddScoped<IPasswordResetTokenRepository, EfPasswordResetTokenRepository>();
        services.AddScoped<ITenantContext, TenantContext>();
        services.AddSingleton((sessionOptions ?? new SessionOptions()).Validate());
        services.AddScoped<SessionService>();
        services.AddHostedService<SessionPurgeService>();
        services.AddScoped<AccountService>();
        services.AddScoped<IApiKeyRepository, EfApiKeyRepository>();
        services.AddScoped<ApiKeyService>();
        services.AddSingleton<IAuthorizationService, RbacAuthorizationService>();
        return services;
    }
}