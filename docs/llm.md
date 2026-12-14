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

## Pi Autonomous Harness (No API Key)

`ProviderKind = "Pi"` profiles delegate to [`earendil-works/pi`](https://github.com/earendil-works/pi)
through the `pi-bridge` service. Pi uses the operator's own authenticated session, so TREX
stores no LLM provider API key for these profiles. See
[ADR 0048](adr/0048-pi-autonomous-harness-sidecar.md) for the trust boundaries.

### Setup

1. **Authenticate Pi on the host** (not inside TREX): run `pi`, then `/login`. The session is
   written to `~/.pi/agent/auth.json`.
2. **Create a least-privilege TREX agent key** at `/system/agent-keys` with `ReadEvidence`
   (and `RunEngagement` when Pi should drive assessment cycles). Copy the plaintext once.
3. **Run the bridge**, either from source or with Compose:

   ```sh
   npm --prefix services/pi-bridge ci
   npm --prefix services/pi-bridge run build
   PI_BRIDGE_AUTH_TOKEN='<random>' \
   TREX_MCP_URL='http://127.0.0.1:8080/mcp' \
   TREX_MCP_API_KEY='<agent key>' \
   PI_CODING_AGENT_DIR="$HOME/.pi/agent" \
   node services/pi-bridge/dist/src/server.js
   ```

   ```sh
   # .env: TREX_PI_BRIDGE_ENABLED=true, PI_BRIDGE_AUTH_TOKEN=..., TREX_MCP_API_KEY=...
   docker compose --profile pi up -d
   ```

4. **Configure the API** with `PiBridge:Enabled=true`, `PiBridge:BaseUrl`
   (Compose: `http://pi-bridge:8090`), and `PiBridge:AuthToken` equal to
   `PI_BRIDGE_AUTH_TOKEN`.
5. **Create and activate a `Pi` profile** in `/system/llm`. The API key field is hidden;
   the model list comes from the harness and `auto` is the default.

### Settings

| Setting | Default | Purpose |
| --- | --- | --- |
| `PiBridge:Enabled` | `false` | Fail closed until an operator opts in. |
| `PiBridge:BaseUrl` | `http://127.0.0.1:8090` | pi-bridge HTTP endpoint. |
| `PiBridge:AuthToken` | empty | Bearer token for `/v1/*`; never logged. |
| `PiBridge:TimeoutSeconds` | `60` | HTTP timeout for bridge calls. |
| `PiBridge:MaxTurnsPerCycle` | `40` | Turn ceiling for one autonomous cycle. |
| `AssessmentRunner:PiMaxTurns` | `20` | Coordinator-side turn bound per cycle. |

`GET /api/system/llm/pi/status` reports whether the bridge is configured/reachable, the Pi
version, authenticated provider names, and discovered models. It never returns tokens, key
material, or `auth.json` contents. When the bridge is disabled or unreachable it returns
`configured`/`reachable` false with a short diagnostic instead of failing the request.
