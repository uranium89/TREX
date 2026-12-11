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

        services.AddSingleton(options ?? new DockerSandboxOptions());
        services.AddSingleton<ISandboxRunner, DockerSandboxRunner>();
        return services;
    }
}