# ADR 0047: Governed web assessment runtime

- Status: Accepted
- Date: 2026-12-14
- Issue: #283

## Context

`IToolExecutionSandbox` is the only path from a governed tool invocation to isolated
execution. Until now `Trex.Api` left it on `UnconfiguredToolSandbox`, which fails closed, and
there was no composition that combined the Docker sandbox runner, the per-engagement egress
proxy, and the pinned tool catalog. Assessment work also needs the engagement and target
context (tenant, engagement, correlation, host, port) at the sandbox boundary so it can bind
the proxy and the evidence chain to exactly one engagement.

The safety invariants are non-negotiable: the sandbox has no direct network route, every
destination is authorized against the current approved RoE, tool images are digest-pinned,
and a missing or invalid configuration fails closed instead of running ungoverned.

## Decision

- `Sandbox:Mode` selects the composition and defaults to `Disabled`.
  - `Disabled`: `UnconfiguredToolSandbox` stays registered and throws
    `InvalidOperationException` on any execution. This is the default for tests and
    non-assessment deployments.
  - `Docker`: register `DockerSandboxRunner`, the default-deny `EgressAuthorizer`, the
    `EgressProxyLeaseManager`, and `SandboxedToolExecutionAdapter` as `IToolExecutionSandbox`.
  - `Mcp`: explicit local-lab opt-in that keeps the existing MCP adapter and local evidence
    capture. It is not a production assessment boundary.
- `ToolExecutionContext` carries trusted engagement context from `GovernedToolDispatcher`
  (which already resolved and authorized host/port) into the sandbox. The legacy
  context-free overload remains for existing adapters and delegates to the old behavior;
  the container adapter rejects it because running without context would bypass proxy
  binding.
- `SandboxedToolExecutionAdapter`:
  - requires `Sandbox:Mode=Docker`,
  - re-validates the tool argument schema,
  - validates `deploy/tools/catalog.json` and resolves the digest-pinned image for the tool
    (exact name, explicit override, or longest dot-prefixed namespace match),
  - acquires an engagement-bound `EgressProxyServer` lease,
  - injects only `HTTP_PROXY`/`HTTPS_PROXY`/`ALL_PROXY` (empty `NO_PROXY`) into the container,
  - runs a fixed argv vector (`<remote tool name> --arguments <validated JSON>`) through
    `ISandboxRunner` with bounded `SandboxLimits`. No host shell or arbitrary binary is
    invoked.
- The engagement Docker network stays `--internal` (no default route). Containers that get a
  proxy also get `--add-host=<ContainerProxyHost>:host-gateway`, so the only reachable
  upstream is the host-side proxy listener. The proxy binds `Sandbox:ProxyBindAddress`
  (default `127.0.0.1`; Docker deployments must bind an address reachable from the bridge,
  and the ADR for that deployment records the exposure).
- `PersistentToolEvidenceCapture` remains the evidence implementation whenever
  `Evidence:EncryptionKeyBase64` is configured; otherwise the unconfigured capture stays and
  fails closed.
- Each `EgressProxyServer` is bound to one `(TenantId, EngagementId)`. Every `CONNECT` and
  plain-HTTP request (including redirects) is re-authorized and audited by
  `EgressAuthorizer`, which resolves DNS at decision time and hands the proxy the authorized
  address set so it never re-resolves.

## Consequences

- Default deployments cannot execute assessment tools; enabling them is an explicit,
  reviewed configuration change plus a validated catalog.
- A sandboxed tool can only reach the egress proxy, and the proxy only reaches in-scope
  destinations with a current approved RoE.
- The catalog is the single allowlist of executable tool images; an unpinned or unlisted
  image is a hard failure, not a fallback.
- The proxy listener is per execution and is torn down with the lease (including on
  cancellation), so no listener outlives its engagement work.
