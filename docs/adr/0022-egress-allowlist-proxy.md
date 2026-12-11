# ADR 0022: Mandatory egress allowlist proxy

- Status: Accepted
- Date: 2026-12-11
- Issue: #29

## Context

Sandbox networking must not depend on the agent or tool cooperating. A worker must have no
direct route to a target; every connection has to pass a boundary that independently
evaluates the current approved RoE and model configuration. Navigation-only checks are
insufficient because subresources, redirects, WebSockets, and DNS changes can escape them.

## Decision

- Sandbox engagement networks are now created with `--internal`, so containers have no
  default route or NAT. The egress proxy must be attached to the engagement network.
- `EgressAuthorizer` (application layer) makes default-deny decisions:
  - exact operator-configured model endpoints are allowed after decision-time DNS
    resolution and audit;
  - everything else goes through `ScopeEvaluator` against the current approved RoE;
  - the decision carries the resolved address set and the proxy connects to one of those
    addresses, never re-resolving the hostname.
- `EgressProxyServer` (infrastructure) implements the boundary:
  - supports `CONNECT` tunnels (TLS/browser path) and absolute-form plain HTTP;
  - re-authorizes every proxy connection and every plain-HTTP request, so redirects to a
    different host require a fresh decision;
  - explicitly denies protocol upgrades (including WebSockets), userinfo, ambiguous
    authorities, origin-form requests, duplicate security headers, and unsupported
    transfer codings;
  - bounds request headers/bodies, connections, and timeouts;
  - denies when authorization or audit fails (fail closed).
- Every allow/deny is audited with a reason by the authorizer/scope engine.

## Consequences

- A sandbox cannot reach a target directly; a proxy sidecar/process must be attached to the
  internal engagement network in production composition.
- Redirects, subresources, and new tunnels are independently authorized.
- Plain HTTP request bodies and responses are proxied without interpreting content;
  chunked request uploads are intentionally unsupported and denied.
- TLS tunnels are authorized at connection establishment; the proxy does not inspect
  encrypted content. Host-level scope decisions therefore apply to the tunnel target.

## Verification

`DockerSandboxRunnerTests` asserts the engagement network reports `Internal=true`.
`EgressProxyServerTests` covers allowed tunnels, out-of-scope denial, plain HTTP forwarding,
redirect re-authorization, changing DNS answers (destination pinned to the decision), IPv6
authorities, ambiguous authorities, WebSocket denial, unsupported framing, and authorization
failure. `EgressAuthorizerTests` covers scope allow/deny, model endpoints, DNS changes,
IPv4-mapped IPv6 normalization, real `localhost` resolution, and ambiguous target denial.
