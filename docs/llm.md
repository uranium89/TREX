# LLM gateway configuration

The gateway uses `Microsoft.Extensions.AI.IChatClient` and provider-neutral contracts in
`Trex.Application/Llm`. Provider adapters live in `Trex.Infrastructure/Llm`.

## Configuration

Secrets belong in environment variables or a secret store, never in source.

```json
{
  "Llm": {
    "DefaultProfile": "default",
    "Providers": {
      "openai": {
        "Type": "openai",
        "BaseAddress": "https://api.openai.com/v1",
        "ApiKey": "<from secret store>",
        "Model": "gpt-4o-mini"
      },
      "anthropic": {
        "Type": "anthropic",
        "ApiKey": "<from secret store>",
        "Model": "claude-3-5-sonnet-latest"
      },
      "local": {
        "Type": "ollama",
        "BaseAddress": "http://localhost:11434/v1",
        "Model": "llama3.1"
      },
      "azure": {
        "Type": "azure-openai",
        "BaseAddress": "https://<resource>.openai.azure.com",
        "Deployment": "<deployment>",
        "ApiVersion": "2024-10-21",
        "ApiKey": "<from secret store>"
      }
    },
    "Profiles": {
      "default": {
        "Name": "default",
        "ProviderOrder": ["openai", "anthropic", "local"],
        "Rotation": "DeterministicPerIntent"
      }
    }
  }
}
```

Provider `Type` accepts `openai`, `azure-openai`, `openai-compatible`, `ollama`, and
`anthropic`.

## Behavior

- `DeterministicPerIntent` picks a stable starting provider from tenant + engagement + intent.
- The selected provider is persisted per intent and reused after retries/restart.
- On failure, the gateway tries the next provider in the chain and records the failure.
- Cancellation is propagated, not treated as failover.
- Structured output uses JSON Schema; tool declarations are proposals only. Tool execution
  goes through the governed tool registry (#27), never the gateway.
- Streaming is available through `LlmGateway.StreamAsync`; OpenAI-compatible providers use
  SSE. Anthropic currently emits one completed update.
- Do not log prompts, API keys, provider bodies, or target data.

## Deterministic mock

`Trex.Application.Llm.Testing.DeterministicMockChatClient` provides scripted `IChatClient`
responses for offline tests: ordered text, tool calls, usage metadata, delays, explicit
failures, cancellation, and replay. An empty script throws `UnexpectedMockRequestException`
rather than returning a success-shaped default. Tests must use this or another local fake;
CI never calls a real provider.


## Live provider verification

CI never calls real providers. To verify a configured provider manually:

```sh
export TREX_LIVE_LLM=1
export TREX_LIVE_PROVIDER=openai   # openai, azure-openai, anthropic, or ollama
export TREX_LIVE_BASE_URL='https://api.openai.com/v1'
export TREX_LIVE_API_KEY='<secret>'
export TREX_LIVE_MODEL='<model>'
# Azure only:
# export TREX_LIVE_DEPLOYMENT='<deployment>'
# export TREX_LIVE_API_VERSION='2024-10-21'

dotnet test tests/Trex.AgentRuntime.Tests --filter FullyQualifiedName~LiveProviderSmokeTests
```

The smoke test is marked skipped by default because live credentials, endpoints, and spend
authorization are environment-specific. Never commit keys or provider response bodies.
