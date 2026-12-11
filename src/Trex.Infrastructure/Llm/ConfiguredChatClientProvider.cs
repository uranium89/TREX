using Microsoft.Extensions.AI;

using Trex.Application.Llm;

namespace Trex.Infrastructure.Llm;

/// <summary>Creates provider-specific clients from configured provider entries.</summary>
public sealed class ConfiguredChatClientProvider : IChatClientProvider, IDisposable
{
    private readonly Dictionary<string, IChatClient> _clients;
    private readonly List<HttpClient> _httpClients = [];

    public ConfiguredChatClientProvider(LlmOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _clients = new Dictionary<string, IChatClient>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, provider) in options.Providers)
        {
            var http = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(Math.Max(1, provider.TimeoutSeconds))
            };
            _httpClients.Add(http);

            var type = provider.Type.Trim().ToLowerInvariant();
            _clients[name] = type switch
            {
                "anthropic" => new AnthropicChatClient(http, provider),
                "azure-openai" or "azure" => new OpenAiCompatibleChatClient(http, provider, azure: true),
                _ => new OpenAiCompatibleChatClient(http, provider, azure: false)
            };
        }
    }

    public IReadOnlyList<string> ProviderNames => _clients.Keys.ToArray();

    public IChatClient GetClient(string providerName)
    {
        if (_clients.TryGetValue(providerName, out var client))
        {
            return client;
        }

        throw new InvalidOperationException($"LLM provider '{providerName}' is not configured.");
    }

    public void Dispose()
    {
        foreach (var http in _httpClients)
        {
            http.Dispose();
        }
    }
}