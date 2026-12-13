# MCP Agent Integration

TREX exposes a Model Context Protocol (MCP) Streamable HTTP server at `POST /mcp` so
external AI agents (Claude Desktop, Cursor, custom MCP clients) can read governance
state and run governed assessment actions — through the **same** authorization, scope,
approval, and audit boundaries as a human operator. Agents never bypass governance:
tool execution routes exclusively through the governed dispatcher, and
denied or out-of-scope calls never reach a target.

## Step 1 — Create a least-privilege agent key

Agent keys are tenant-scoped, capability-bound machine credentials. Create one with
only the capabilities the agent needs:

- **Console:** `/system/agent-keys` → **Create key** (name, optional expiry days,
  capabilities). The plaintext key is shown **once** — copy it immediately and store
  it in your secret manager. Closing the dialog discards it; only its SHA-256 hash
  is kept server-side.
- **CLI:**

```sh
export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=<local-only>'
dotnet run --project tools/Trex.Admin -- agent-key create \
  --tenant default --name scan-agent \
  --capability ReadEvidence --capability ViewAudit --capability RunEngagement
```

Typical capability sets:

| Agent job | Capabilities |
| --- | --- |
| Read-only reporting agent | `ReadEvidence`, `ViewAudit` |
| Assessment-driving agent | `ReadEvidence`, `ViewAudit`, `RunEngagement` |
| Approval-capable reviewer flow | add `ApproveActions` only if a human-delegated decision path truly requires it |

Rotate (`agent-key rotate` / console **Rotate**) or revoke (`… revoke` / console
**Revoke**, confirmation-gated) at any time; revocation takes effect immediately and
both actions are audited. Agent actions are attributed to a `ServiceAccount` actor in
the audit trail, and agents **cannot approve their own approval requests**.

## Step 2 — Configure your MCP client

Point any Streamable HTTP MCP client at `/mcp` with the key as a Bearer token:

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

Notes:

- Serve `/mcp` over HTTPS in any real deployment; the key is a bearer credential.
- Failed authentication always returns the same generic error — and never put keys
  in URLs, query strings, or logs.
- The key itself determines the tenant; there is no tenant switch header to set.

## Step 3 — Available tools and resources

### Read tools (require `ReadEvidence`; audit requires `ViewAudit`)

| Tool | Purpose |
| --- | --- |
| `trex.list_engagements` | List engagements in the key's tenant. |
| `trex.get_engagement` | One engagement's governance summary. |
| `trex.list_findings` | List findings (optionally scoped). |
| `trex.get_finding` | One finding's detail. |
| `trex.search_assets` | Search the tenant asset inventory. |
| `trex.list_approvals` | List approval requests. |
| `trex.pending_approvals` | Count/list approvals awaiting a human. |
| `trex.list_audit` | Tenant audit records (requires `ViewAudit`). |

Read tools expose summaries only — no RoE hashes, credentials, or raw evidence.

### Action tools (require `RunEngagement`)

| Tool | Purpose |
| --- | --- |
| `trex.run_tool` | Run an allowlisted tool through the governed dispatcher (scope, approval, stop state, rate limits, evidence, audit). Tool arguments are proposals; the dispatcher decides. |
| `trex.transition_engagement` | Pause, resume, complete, or abort an engagement. **Start is human-only** (an agent cannot start an engagement or approval-gate it into existence), and **resume requires a current approved RoE**. |

Agents cannot create their own approval requests to bless their own actions: when
policy requires approval, `trex.run_tool` returns `Approval required` (below).

### Resources

| Resource | Content |
| --- | --- |
| `trex://engagements/{id}` | Engagement summary for context injection. |
| `trex://findings/{id}` | Finding summary for context injection. |

## Step 4 — Handling "Approval required"

1. `trex.run_tool` returns `Approval required` with the pending approval's identity
   when policy gates the action. The run has **not** executed.
2. A human reviewer decides in the console (engagement **Interception approval** tab
   or `/system/approvals`). Self-approval is blocked for the requesting actor,
   including agent `ServiceAccount`s.
3. The agent then re-runs the tool call with the approved `approvalId`. The
   dispatcher re-checks scope, policy, stop state, and expiry at execution time —
   approval is not a blank cheque.

If the approval is denied or expires, the re-run is refused with the same generic
denial reporting as any policy refusal. Build agents to stop and surface the denial
to a human rather than retrying variations around it.

## Hardening

- **Disable the surface entirely** when unused: `Mcp:Enabled=false`
  (Compose: `TREX_MCP_ENABLED=false`) removes the `/mcp` endpoint.
- **Bound request size:** `Mcp:MaxRequestBytes` (default 1 MiB;
  Compose: `TREX_MCP_MAX_REQUEST_BYTES`).
- **Least privilege:** grant the smallest capability set per key, set expiries, and
  rotate on suspicion of leak. Per-key rate limiting applies at the endpoint.
- **Audit attribution:** every agent call is recorded under its `ServiceAccount`
  actor with the key identity — review `/system/logs` and engagement audit views
  after incidents.
- **Network posture:** serve `/mcp` only behind your normal authenticated ingress;
  the Bearer key complements, never replaces, network controls.

## Troubleshooting

| Symptom | Likely cause |
| --- | --- |
| `401` on every call | Wrong/expired/revoked key, or missing `Authorization: Bearer` header. Keys are shown once — rotate to issue a replacement. |
| `403` from a tool call | Missing capability for that tool, out-of-scope target, active stop, or policy `Forbid`. Read the denial reason; do not retry around it. |
| `Approval required` loop | A human must decide the pending approval first (step 4). Check `/system/approvals`. |
| `404` on `/mcp` | MCP disabled (`Mcp:Enabled=false`) or wrong path — the endpoint is exactly `POST /mcp`. |
| Payload too large | Exceeds `Mcp:MaxRequestBytes`; shrink the request or raise the limit deliberately. |

For the operator-side reference (endpoint internals, limits, and safety notes), see
[mcp-server.md](../operations/mcp-server.md) and
[ADR 0045](../adr/0045-mcp-server-for-agents.md).
