using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Trex.Application.Agent;
using Trex.Application.Llm;

namespace Trex.Infrastructure.Llm;

/// <summary>Composition for the provider-neutral LLM gateway.</summary>
public static class LlmServiceCollectionExtensions
{
    public static IServiceCollection AddTrexLlm(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = configuration.GetSection("Llm").Get<LlmOptions>() ?? new LlmOptions();
        if (options.Profiles.Count == 0 && options.Providers.Count > 0)
        {
            options.Profiles["default"] = new LlmProfile(
                "default",
                options.Providers.Keys.ToArray());
            options.DefaultProfile = "default";
        }

        services.AddSingleton(options);
        services.AddSingleton<IChatClientProvider, ConfiguredChatClientProvider>();
        services.AddScoped<ILlmProviderSelectionStore, EfLlmProviderSelectionStore>();
        services.AddSingleton(new LlmGatewayOptions
        {
            Profiles = options.Profiles,
            DefaultProfile = options.DefaultProfile
        });

        var piBridgeOptions = configuration.GetSection("PiBridge").Get<PiBridgeOptions>()
            ?? new PiBridgeOptions();
        services.AddSingleton(piBridgeOptions);
        services.AddSingleton<PiBridgeHttpClient>();
        services.AddSingleton<IPiBridgeAdminClient>(
            serviceProvider => serviceProvider.GetRequiredService<PiBridgeHttpClient>());
        services.AddSingleton<ILlmProfileClientFactory, LlmProfileClientFactory>();
        services.AddScoped<ILlmProfileResolver, DbLlmProfileResolver>();
        services.AddScoped<IPiAutonomousRunner, PiBridgeAutonomousRunner>();

        services.AddScoped<LlmGateway>();
        return services;
    }
}