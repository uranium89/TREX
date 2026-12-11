# ADR 0015: MCP client and governed tool registry

- Status: Accepted
- Date: 2026-12-11
- Issue: #27

## Context

Models propose tool calls, but tools are the point where an assessment touches a target. A
tool must never run directly from model output or bypass scope, policy, approval, sandbox,
evidence, and audit. Tool capabilities must be explicit, versioned, allowlisted, and
human-approved.

## Decision

- Register persistent MCP servers and tool definitions in PostgreSQL. Both registration and
  engagement allowlist changes require a Human actor and write audit records. Model/rule
  actors are rejected.
- Tools are versioned. A tool has a trusted action class, a strict JSON Schema for arguments,
  an MCP server id/remote name, and explicit target-host/target-port argument names. Changing
  a tool creates a new version; an allowlist references one exact version.
- Argument schemas use a strict subset of JSON Schema: object/string/number/integer/boolean/
  array, required/properties/additionalProperties, enum, min/max, length, and safely-bounded
  patterns. Unknown schema keywords, duplicate/unknown arguments, oversized/deep input, and
  unsupported types are rejected before dispatch.
- `GovernedToolDispatcher` is the only execution path:
  1. resolve the latest enabled tool and exact allowlist entry;
  2. validate arguments;
  3. read target host/port from trusted argument names;
  4. check durable stop state;
  5. run the existing action policy/approval evaluator, which also runs the default-deny
     scope engine;
  6. only then call the sandbox adapter;
  7. capture evidence and audit the result.
  Any denial/approval-required result returns before the sandbox.
- `IMcpClient` is an HTTP JSON-RPC MCP subset (`tools/list`, `tools/call`) with explicit
  transport, timeout, cancellation, JSON-RPC error, and malformed-response failures.
- Sandbox and evidence adapters are ports. Until M3/M4 provide real adapters, the default
  composition fails closed rather than silently executing or skipping evidence.

## Consequences

- Tools cannot self-register or change their class/schema from model output.
- Denied calls never reach the MCP server; tests assert sandbox call count is zero.
- Approval is consumed by the existing action-policy path; approved calls still re-check
  scope and stop state.
- The HTTP MCP subset does not yet negotiate sessions/initialize; it is suitable for local
  approved servers and tests. A richer transport can implement the same port later.
- Tool definitions and server endpoints are tenant-scoped; cross-tenant access is denied.

## Verification

- Schema tests cover valid/invalid arguments, unknown keywords, oversized/deep input.
- Registry tests cover human-only registration, audit, disabled servers, invalid schemas,
  version matching, and model rejection.
- Dispatcher tests cover unknown/not-allowlisted/invalid/out-of-scope/stopped denials without
  sandbox calls, approval-required then approved execution, sandbox/evidence failure, and the
  successful audit/evidence path.
- MCP tests cover tools/list, tools/call, JSON-RPC errors, malformed responses, HTTP failures,
  timeouts, and cancellation.
- PostgreSQL tests cover registry/allowlist round-trip, tenant isolation, and duplicate
  name/version rejection.
