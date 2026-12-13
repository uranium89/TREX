# MCP server for AI agents

TREX exposes a Model Context Protocol (MCP) server at `POST /mcp` so external AI agents can read
governance state and run governed assessment actions through the same authorization, scope,
approval, and audit boundaries as a human operator. Agents never bypass governance: `trex.run_tool`
routes exclusively through the governed tool dispatcher, and denied/out-of-scope calls never reach
a target.

## Create an agent key

Agent keys are tenant-scoped, capability-bound, and shown exactly once.

Console: open `/system/agent-keys` (requires `ManageIntegrations`), create a key with the
capabilities the agent needs, and copy the key before dismissing.

CLI:

```sh
export ConnectionStrings__Trex='Host=localhost;Database=trex;Username=trex;Password=...'
dotnet run --project tools/Trex.Admin -- agent-key create \
  --tenant default --name "scan-agent" --capability ReadEvidence --capability RunEngagement
```

Rotate or revoke from the same console or `Trex.Admin agent-key rotate|revoke`.

## Connect an MCP client

Point any Streamable HTTP MCP client at `/mcp` with a Bearer key:

```json
{
  "mcpServers": {
    "trex": {
      "url": "https://trex.example.com/mcp",
      "headers": { "Authorization": "Bearer <key>" }
    }
  }
}
```

## Available tools

Read (require `ReadEvidence`, audit requires `ViewAudit`): `trex.list_engagements`,
`trex.get_engagement`, `trex.list_findings`, `trex.get_finding`, `trex.search_assets`,
`trex.list_approvals`, `trex.pending_approvals`, `trex.list_audit`.

Actions (require `RunEngagement`): `trex.run_tool` (executes an allowlisted tool through the
governed dispatcher) and `trex.transition_engagement` (pause/resume/complete/abort; resume needs a
current approved RoE). `trex.run_tool` may return `Approval required` — create and decide the
approval in the UI; the agent then re-runs with the approved `approvalId`.

Resources: `trex://engagements/{id}` and `trex://findings/{id}`.

## Safety and operation

- Keys are stored only as SHA-256 hashes; rotate and revoke are audited.
- Failed authentication always returns the same error; never expose keys in URLs or logs.
- Disable the whole surface with `Mcp:Enabled=false` (or `TREX_MCP_ENABLED=false`).
- Bound request size with `Mcp:MaxRequestBytes` (default 1 MiB).
- Agent actions are attributed to a `ServiceAccount` actor in the audit trail; agents cannot
  self-approve their own approval requests.
- See [ADR 0045](../adr/0045-mcp-server-for-agents.md) for the design.
