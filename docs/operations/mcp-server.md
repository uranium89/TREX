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

## Which port does the MCP endpoint use?

The MCP endpoint is served by whichever `Trex.Api` instance is running. Agent client
configuration must match that instance:

| Topology | MCP endpoint |
| --- | --- |
| Containerized API (`docker compose up`, default) | `http://127.0.0.1:8080/mcp` |
| Host-run API (ADR 0047 local evaluation, `deploy/tools/run-host-api.sh`) | `http://127.0.0.1:8090/mcp` |

A mismatch appears as a connection-refused error in the MCP client, not as a server-side
error, so check the port first when an agent cannot connect. The same Bearer agent key works
with either endpoint; keep it out of URLs and logs (in `.env` it is `TREX_MCP_API_KEY`, and
it is never committed). Both endpoints are loopback only; never expose them beyond
`127.0.0.1`. See
[docker-compose.md](docker-compose.md#local-evaluation-topology-host-run-api-adr-0047) for
the host-run topology.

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
