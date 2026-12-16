using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Sandbox;

namespace Trex.Infrastructure.Sandbox;

public static class SandboxServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Docker sandbox runner. Production composition must call this; the
    /// runner fails closed when Docker or the image is unavailable.
    /// </summary>
    public static IServiceCollection AddTrexSandbox(
        this IServiceCollection services,
        DockerSandboxOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton((options ?? new DockerSandboxOptions()).Validate());
        services.AddSingleton<ISandboxRunner, DockerSandboxRunner>();
        return services;
    }

    /// <summary>
    /// Registers the default-deny egress authorizer. Scope evaluation and audit must already
    /// be registered. A proxy server is created per engagement with
    /// <see cref="EgressProxyOptions"/>; it is intentionally not a singleton.
    /// </summary>
    public static IServiceCollection AddTrexEgressAuthorization(
        this IServiceCollection services,
        ModelEndpointOptions? modelEndpoints = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton(modelEndpoints ?? new ModelEndpointOptions());
        services.AddScoped<IEgressAuthorizer, EgressAuthorizer>();
        return services;
    }
}