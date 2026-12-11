using Microsoft.Extensions.AI;

using Trex.Infrastructure.Llm;

namespace Trex.AgentRuntime.Tests.Llm;

/// <summary>
/// Opt-in smoke test for a real provider. It is skipped in CI because live credentials,
/// endpoints, and spend authorization are environment-specific. Run with
/// TREX_LIVE_LLM=1 plus the provider variables documented in docs/llm.md.
/// </summary>
public sealed class LiveProviderSmokeTests
{
    [Fact(Skip = "Opt-in live provider test; set TREX_LIVE_LLM and provider variables.")]
    public async Task Configured_real_provider_returns_a_bounded_response()
    {
        var provider = Environment.GetEnvironmentVariable("TREX_LIVE_PROVIDER") ?? "openai";
        var type = provider.ToLowerInvariant();
        var options = new LlmProviderOptions
        {
            Type = type,
            BaseAddress = Environment.GetEnvironmentVariable("TREX_LIVE_BASE_URL"),
            ApiKey = Environment.GetEnvironmentVariable("TREX_LIVE_API_KEY"),
            Model = Environment.GetEnvironmentVariable("TREX_LIVE_MODEL"),
            Deployment = Environment.GetEnvironmentVariable("TREX_LIVE_DEPLOYMENT"),
            ApiVersion = Environment.GetEnvironmentVariable("TREX_LIVE_API_VERSION"),
            TimeoutSeconds = 60
        };

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        using IChatClient client = type == "anthropic"
            ? new AnthropicChatClient(http, options)
            : new OpenAiCompatibleChatClient(
                http,
                options,
                azure: type is "azure" or "azure-openai");

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Reply with the word pong.")],
            new ChatOptions { MaxOutputTokens = 16 });

        Assert.False(string.IsNullOrWhiteSpace(response.Text));
    }
}