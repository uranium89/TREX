using Microsoft.Extensions.AI;

using Trex.Application.Llm;

namespace Trex.Infrastructure.Llm;

/// <summary>
/// Creates the chat client for a resolved database profile. Pi profiles always go through the
/// Pi harness; other kinds reuse a matching statically configured provider when one exists,
/// otherwise a profile-local adapter is built from the stored base URL and key.
/// </summary>
public sealed class LlmProfileClientFactory : ILlmProfileClientFactory, IDisposable
{
    private readonly IChatClientProvider _configured;
    private readonly PiBridgeHttpClient _piBridge;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(100) };

    public LlmProfileClientFactory(
        IChatClientProvider configured,
        PiBridgeHttpClient piBridge)
    {
        _configured = configured ?? throw new ArgumentNullException(nameof(configured));
        _piBridge = piBridge ?? throw new ArgumentNullException(nameof(piBridge));
    }

    public IChatClient Create(ResolvedLlmProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.IsPiHarness)
        {
            return new PiChatClient(_piBridge);
        }

        var normalized = Normalize(profile.ProviderKind);
        var configuredName = _configured
            .ProviderNames
            .FirstOrDefault(name => Normalize(name) == normalized);
        if (configuredName is not null)
        {
            return _configured.GetClient(configuredName);
        }

        var options = new LlmProviderOptions
        {
            Type = profile.ProviderKind,
            BaseAddress = profile.BaseUrl,
            ApiKey = profile.ApiKey,
            Model = profile.ModelId
        };
        return normalized switch
        {
            "anthropic" => new AnthropicChatClient(_http, options),
            "azureopenai" or "azure" => new OpenAiCompatibleChatClient(_http, options, azure: true),
            _ => new OpenAiCompatibleChatClient(_http, options, azure: false)
        };
    }

    public void Dispose() => _http.Dispose();

    private static string Normalize(string value) =>
        value.Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();
}