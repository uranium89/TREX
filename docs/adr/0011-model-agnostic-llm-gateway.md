# ADR 0011: Model-agnostic LLM gateway

- Status: Accepted
- Date: 2026-12-11
- Issue: #20

## Context

Planner and worker logic must not depend on a provider SDK. Provider outages and model
differences must not duplicate tool execution, reset budgets, or leak prompts/secrets. Tests
must run without network access or credentials.

## Decision

- Use `Microsoft.Extensions.AI.IChatClient` at the application boundary. Application code sees
  `IChatClient` plus provider-neutral request/response contracts; it never sees a provider SDK.
- Provider adapters live only in `Trex.Infrastructure/Llm`:
  - OpenAI-compatible adapter for OpenAI, OpenAI-compatible endpoints, and Ollama.
  - Azure OpenAI via the same adapter with deployment path and `api-key` header.
  - Anthropic Messages API adapter.
- Profiles define an ordered provider chain and a rotation mode. `DeterministicPerIntent`
  uses a stable hash of tenant/engagement/intent to pick a starting provider; `Ordered`
  always starts at the first provider. A successful provider selection is persisted per
  intent in `llm_provider_selections`, so retries and restarts stay on the same provider.
- Failover walks the profile chain from the selected provider. Provider failures are recorded
  as `LlmProviderFailure` values and surfaced; cancellation is never treated as failover.
  A later call uses the persisted provider.
- Streaming is exposed through `LlmGateway.StreamAsync`; the OpenAI-compatible adapter parses
  SSE. Anthropic currently returns the completed response as one stream update.
- Structured responses set `ChatOptions.ResponseFormat` from a JSON Schema. Tool declarations
  are converted to `AIFunctionDeclaration`; incoming `FunctionCallContent` is mapped to
  provider-neutral `LlmToolCall`. This layer only proposes tool calls; it never executes them.
- Provider errors, timeouts, malformed JSON/tool arguments, and cancellation are explicit.
  Prompts, API keys, and provider response bodies are not logged by this layer.

## Consequences

- The gateway can rotate/fail over without changing planner code. Tool execution, budgets,
  scope, approvals, and audit remain separate enforcement layers.
- A provider selection can become stale if configuration removes that provider; the gateway
  then falls back to deterministic selection from the configured chain.
- Streaming failover before the first emitted update is possible; after partial output the
  stream fails rather than duplicating model work.
- Azure/Anthropic support depends on valid endpoints, keys, and model/deployment names in
  configuration or a secret store. No secrets belong in source.

## Verification

- Gateway tests cover deterministic rotation, sticky selection, failover, restart, concurrent
  intents, all-provider failure, structured schema/tool forwarding, streaming, and cancellation.
- Adapter tests use a fake HTTP handler to cover OpenAI text/tool/usage parsing, SSE streaming,
  provider HTTP errors, Anthropic parsing, and Azure deployment/header construction.
- Persistence uses `llm_provider_selections` with the reviewed migration in this PR.
