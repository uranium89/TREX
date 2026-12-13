# ADR 0045: MCP server for external AI agents

- Status: Accepted
- Date: 2026-12-13
- Issue: #186

## Context

TREX is operated by humans through the Blazor UI, but operators increasingly want to drive it
from other AI agents (Claude, Cursor, custom harnesses). The platform already speaks MCP as a
*client* — it consumes external MCP servers as governed assessment tools (ADR 0015). What is
missing is the reverse direction: exposing TREX's own governed capabilities as an MCP *server*
so an external agent can read governance state and run assessment actions without a human in the
loop, while preserving every safety invariant.

## Decision

- Expose a Model Context Protocol (Streamable HTTP) server at `POST /mcp` using JSON-RPC 2.0
  (`initialize`, `tools/list`, `tools/call`, `resources/list`, `resources/read`).
- Authenticate agents with tenant-scoped, capability-bound machine API keys. Keys are 32 random
  bytes, generated server-side, returned once in plaintext, stored only as a SHA-256 hash, and
  revocable. A failed key is always the same `-32001`; the key itself determines the tenant.
- Agent requests carry a `ServiceAccount` actor, so audited actions are distinguishable from
  humans. Agents authenticate via `Authorization: Bearer <key>`.
- Expose read-only tools (`trex.list_engagements`, `trex.get_engagement`, `trex.list_findings`,
  `trex.get_finding`, `trex.search_assets`, `trex.list_approvals`, `trex.pending_approvals`,
  `trex.list_audit`) and `trex://` resources, each gated on `ReadEvidence`/`ViewAudit` and tenant
  scoping, and shaped only from read-only summaries (no RoE hashes, credentials, or raw evidence).
- Expose governed action tools: `trex.run_tool` routes exclusively through
  `IGovernedToolDispatcher` (scope, approval, stop state, rate limits, evidence, audit) and
  `trex.transition_engagement` exposes only pause/resume/complete/abort (start and
  approval-gating transitions remain human-only; resume requires an approved RoE). Agents do not
  create their own approval requests; `run_tool` returns `RequireApproval` and a human decides.
- Manage keys from the `/system/agent-keys` console and `Trex.Admin agent-key` CLI, gated by
  `ManageIntegrations`.

## Consequences

- External agents become first-class operators but cannot bypass governance: every action path
  reuses the existing default-deny dispatcher and approval services.
- Machine credentials are audited distinctly (new `ServiceAccount` actor category); keys are
  revocable and never persisted in plaintext.
- The MCP surface is an opt-out kill switch (`Mcp:Enabled`, default true) with a bounded request
  size (`Mcp:MaxRequestBytes`).
- stdio transport and agent-initiated approval requests are out of scope for M10.
- Safety-critical code paths (`run_tool`, transitions, credential hashing) require focused tests
  and at least two human reviewers per the working agreement.

## Verification

- `tests/Trex.Api.Tests/McpProtocolTests.cs`, `McpAuthTests.cs`, `McpReadToolsTests.cs`,
  `McpActionToolsTests.cs`, `AgentKeyAdminApiTests.cs`, and `McpEndToEndTests.cs` cover the
  protocol, authentication, read/action tools, key administration, and the full init → list →
  read → governed-run flow.
- `tests/Trex.Governance.Tests/Identity/ApiKeyServiceTests.cs` and
  `tests/Trex.Infrastructure.Tests/Identity/ApiKeyRepositoryTests.cs` cover key hashing,
  validation, rotation, revocation, and tenant isolation.
