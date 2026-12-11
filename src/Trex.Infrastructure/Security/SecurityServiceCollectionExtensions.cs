using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Security;

namespace Trex.Infrastructure.Security;

public static class SecurityServiceCollectionExtensions
{
    public static IServiceCollection AddTrexSecrets(
        this IServiceCollection services,
        IKeyWrappingProvider keyWrappingProvider)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(keyWrappingProvider);

        services.AddSingleton(keyWrappingProvider);
        services.AddSingleton<IEnvelopeEncryptionService, EnvelopeEncryptionService>();
        services.AddScoped<ISecretRepository, EfSecretRepository>();
        services.AddScoped<SecretService>();
        return services;
    }
}