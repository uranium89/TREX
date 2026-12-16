# ADR 0048: Pi autonomous harness sidecar

- Status: Accepted
- Date: 2026-12-14
- Issue: #299

## Context

Operators want autonomous assessments backed by subscription/OAuth-authenticated models
without copying raw LLM provider API keys into TREX. [`earendil-works/pi`](https://github.com/earendil-works/pi)
is an agent harness that keeps its own authenticated session under `~/.pi/agent/auth.json`.
TREX already exposes governed capabilities over `POST /mcp` (ADR 0045) and executes
assessment tools only through the governed dispatcher and sandbox (ADR 0047).

Embedding a Node.js runtime and Pi inside `Trex.Api` would break the pure `.NET` API boundary,
expand the API attack surface, and put host-level agent capabilities next to the governance
plane. Pi also ships built-in `bash`, `read`, `write`, and `edit` tools that must never be
reachable from an autonomous assessment loop.

## Decision

- Run Pi in a dedicated **`pi-bridge` sidecar/host service** (`services/pi-bridge`), never
  inside `Trex.Api`. `Trex.Api` stays pure `.NET`, non-root, with no embedded Node.js or host
  shell execution.
- `pi-bridge` always spawns Pi as `pi --mode rpc --no-session --no-tools` and attaches only
  the TREX MCP extension (`trex-mcp.ts`) for autonomous runs via `-e`. Pi's built-in tools are
  therefore disabled; the only actions available are TREX's governed `trex.*` MCP tools.
- The extension authenticates to `POST /mcp` with a **human-created, capability-bound
  `ServiceAccount` key** (ADR 0045), forwards `AbortSignal`, and turns an
  `Approval required` tool error into explicit guidance to stop requesting tools and report
  the pending approval to a human.
- `pi-bridge` exposes a small HTTP API (`/health`, `/v1/status`, `/v1/models`,
  `/v1/agent-runs`, `/v1/agent-runs/{id}/abort`, `/v1/completions`). It binds `127.0.0.1` by
  default and refuses to start on a non-loopback host without `PI_BRIDGE_AUTH_TOKEN`; every
  `/v1/*` request requires a constant-time-compared bearer token (an empty token never
  matches). `/health` is a static liveness probe and provider details live behind
  `/v1/status`. Caller run ids must be unique (409 on duplicates), limits are clamped, and
  runs are aborted when the client disconnects. It never logs or returns bridge tokens, MCP
  keys, `auth.json` contents, or unbounded provider output.
- TREX resolves LLM profiles from the database (`ILlmProfileResolver` /
  `DbLlmProfileResolver`). A profile with `ProviderKind = "Pi"` requires **no API key** and is
  served by `PiChatClient` for completions and `IPiAutonomousRunner` /
  `PiBridgeAutonomousRunner` for autonomous cycles.
- `EngagementRunnerCoordinator` keeps every existing gate around a Pi cycle: engagement
  must be `Running`, a current approved RoE is required, `WorkGate` is acquired, budget is
  reserved/reconciled, and audit records the outcome. Cancellation (kill switch or lease loss)
  immediately calls `POST /v1/agent-runs/{id}/abort` on the bridge.
- Docker Compose runs `pi-bridge` only under the explicit `pi` profile. `PiBridge__Enabled`
  defaults to `false`, no host port is published, the service joins the internal `trex`
  network, and it keeps the stack's hardening conventions (`no-new-privileges`, `cap_drop:
  ALL`, resource limits). The authenticated Pi directory is mounted from `PI_AGENT_DIR`.

## Consequences

- No provider API keys need to live in TREX for Pi-backed profiles; authentication is owned
  by the operator's Pi session and can be revoked outside TREX.
- An autonomous agent still cannot bypass scope, allowlists, approvals, stop state, rate
  limits, or audit: Pi can only call what the MCP server exposes, and `trex.run_tool` routes
  exclusively through `IGovernedToolDispatcher`.
- Default deployments are unchanged. When the bridge is disabled or unreachable, the status
  endpoint reports a clean fail-closed state and Pi clients throw an explicit error instead of
  falling back to ungoverned execution.
- `pi-bridge` is a separate Node.js image and a separate trust boundary; hardening and
  updates are independent from the API image.
- The Pi session directory and TREX agent key are operator-managed secrets. Mounting them is
  explicit, and `.env.example` contains placeholders only.

## Verification

- `services/pi-bridge` node tests: `--no-tools` is always passed, RPC framing and usage
  accounting, abort escalation, MCP extension registration/forwarding, `Approval required`,
  bearer `401`s, and no secret leakage.
- `Trex.AgentRuntime.Tests`: `PiChatClientTests`, `DbLlmProfileResolverTests`,
  `PiBridgeAutonomousRunnerTests`.
- `Trex.Api.Tests`: `LlmAdminApiTests`, `EngagementRunnerPiTests`, `RunToolIngestionTests`.
- `DockerComposeDeploymentTests` asserts the opt-in `pi` profile, fail-closed default, and
  container hardening; `docker compose --profile pi config -q` validates the file.
