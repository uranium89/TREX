# System Administration

The `/system/*` consoles configure identities, AI/tooling registries, governance gates,
and platform behavior. Changes here affect every engagement in the tenant, so most
actions are capability-gated server-side: if you lack the capability, the API returns
`403` and the console tells you which capability is missing instead of failing silently.

> **Shown-once secrets.** Agent keys and password reset tokens are displayed exactly
> once, stored only as hashes, and must never be placed in URLs, query strings, logs,
> tickets, or chat. Copy them at creation time and deliver them out-of-band.

## Identity & access

### Accounts (`/system/accounts`)

Tenant email/password accounts. The table shows email, display name, roles, status
(`Active` / `Locked` / `Disabled`), and failed-login/lockout state. Passwords are
never displayed.

- **Create account** — email, display name, temporary password, and roles
  (`Admin`, `EngagementLead`, `Operator`, `Reviewer`, `Auditor`). Password policy:
  at least 12 characters spanning three of four character classes, and never the
  user's email or display name. The server re-validates everything.
- **Roles** — edit role assignments in a dialog.
- **Disable / Enable** — disable is confirmation-gated and takes effect immediately.
  **The last active administrator of a tenant cannot be disabled or demoted** — the
  API rejects it so a tenant can never lock itself out of administration.
- **Unlock** — clears a lockout (five failed sign-ins lock an account for 15 minutes).
- **Reset** — issues a one-time reset token (shown once, expires after 30 minutes,
  stored only as a hash). Redeeming it revokes all of the account's sessions. There
  is no self-service email reset; deliver tokens out-of-band.

### Agent keys (`/system/agent-keys`)

Machine credentials for MCP/agent access (see
[MCP Agent Integration](MCP-Agent-Integration.md)).

- **Create key** — name, optional expiry in days, and least-privilege capabilities.
  The plaintext key is shown **once** in a modal; closing it discards the plaintext
  forever (only its hash is kept).
- **Rotate** — issues a replacement key (also shown once); **Revoke** is
  confirmation-gated and takes effect immediately.
- Status shows Active/Revoked with last-used time. Agents act as audited
  `ServiceAccount` actors and **cannot approve their own approval requests**.

## AI & tooling configuration

### LLM (`/system/llm`)

- **Model profiles** tab — provider profiles (name, provider kind, model, optional
  base URL, rate limits, priority, thinking mode) with health/circuit state and
  failure counts. **Set as active** promotes a profile to the default. Stored provider
  keys are never displayed — cards show only the final key suffix (`...wxyz`), and
  edits submit a replacement secret only when you enter one.
- **Retry & backoff** tab — max retries, base/max delay, circuit-break seconds, and
  pool failover. See [llm.md](../llm.md) for gateway behavior.

### Agents (`/system/agents`)

Agent definitions as cards (built-in vs custom, bound MCP/skill/tool counts). The
editor sets key (locked for built-ins), display name, description, system prompt, and
an optional model-profile override. Built-in agents cannot be deleted.

### MCP servers (`/system/mcp`)

Governed registry of external MCP servers: name, endpoint, version, enabled switch,
approved-by/at. Endpoints resolving to loopback/private/metadata addresses are
rejected. **Test** probes the server and lists its remote tools in a drawer;
**Enable/Disable** and **Delete** (confirmation-gated) take effect immediately.

### Skills (`/system/skills`)

Reusable Markdown playbooks ("skills") with an enabled flag. Skills are untrusted
guidance: they cannot override RoE, scope, or tool allowlists, however they are
worded. Create/edit in the inline editor; delete is confirmation-gated.

### Tools (`/system/tools`)

- **Built-in tools** — the platform catalogue (name, reference, purpose), read-only.
- **Custom tools** — tools bound to a registered MCP server: name, remote tool name,
  action class, parameters schema (JSON), enabled switch. Registration defaults to
  version 1 with `target_host`/`target_port` arguments, and requires selecting an
  MCP server first.

### Pinned tool catalog (`deploy/tools/catalog.json`)

Assessment tool *images* are allowlisted only through `deploy/tools/catalog.json` —
the single source of truth, validated in CI:

```sh
dotnet run --project src/Trex.Sandbox.Runner -- tools validate --catalog deploy/tools/catalog.json
```

Every entry must use an immutable `repository@sha256:<digest>` reference (mutable tags
are rejected), carry a CycloneDX SBOM and a scan report whose hash matches and whose
critical/high counts are **0**, and record human review (approver, timestamp, change
reference). An empty catalog is valid and means no tool image is approved yet. Never
edit the catalog out-of-band or weaken the gate — changes go through PR review
(see [`deploy/tools/README.md`](../../deploy/tools/README.md)).

## Governance, interception & integrations

### Approval records (`/system/approvals`)

Tenant-wide approval records with status/decided-by filters and server pagination.
Pending records can be **Allow**ed or **Deny**ed here — except your own requests,
which show "Self-approval blocked" (the API enforces this regardless of the UI).

### Interception rules (`/system/interception-rules`)

Command interception rules evaluated before execution: matcher (`String`, `Regex`,
`ArgvPrefix` — JSON-array patterns), pattern, action (`Ask` / `Allow` / `Deny`),
reason, priority, enabled. Create/edit in the editor card; delete is
confirmation-gated. The **Test a command safely** card evaluates a command against a
matcher/pattern pair without executing anything and reports matched/not-matched —
including when auto-allow is denied and human approval is required.

### Asset interception (`/system/asset-interception`)

Tenant-wide target gates: pattern + kind (`Host`, `Cidr`, `DomainSuffix`) + gate mode
(`RequireApproval`, `Deny`, `AllowInRoe`) + notes. Posture reminder:

- **AllowInRoe** — the asset follows the approved RoE scope.
- **RequireApproval** — visible but cannot be scanned until an individual approval exists.
- **Deny** — blocked regardless of RoE.
- **PendingTargetApproval** — outside known scope; never scanned automatically.

### Notifications (`/system/notifications`)

Notification channels (kind, name, target, enabled, secret reference) with
**Validate** round-trips per channel. Delivery persistence is not enabled in this
deployment, so the page makes no delivery claims. Webhooks, SIEM streaming, and
Jira/ServiceNow ticket sync are configured as integrations behind the same
capability gates; see [operations/](../operations/) for deployment-specific notes.

### Logs (`/system/logs`)

Bounded, redacted backend log stream. Polling is incremental (by log sequence, every
3 seconds) and the client buffer is capped at 1,000 lines. **Pause** freezes the
stream without losing the buffer; **Clear** empties the view. Filter by text/component
and level; counters show lines, warnings, and errors. Logs never contain prompts,
provider bodies, cookies, or target payloads.

### Settings (`/system/settings`)

Tenant defaults: maximum concurrent workers and noise-governor profile, default
task/intent token and turn budgets, and default retention days (legal holds always
win over retention expiry). The **Egress / SSRF verification** card runs the
self-check against an outbound URL and reports the allowed/blocked verdict with its
detail — use it after changing webhook or provider endpoints.

## CLI reference (`tools/Trex.Admin`)

For headless administration, `Trex.Admin` operates directly on the tenant store.
Passwords are always read from **stdin**, never from arguments:

```sh
export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=<local-only>'

# First administrator (--migrate only when the schema is not applied yet)
printf '%s\n' "$TREX_ADMIN_PASSWORD" | dotnet run --project tools/Trex.Admin -- \
  create-admin --tenant default --email admin@example.com --display-name "Initial Admin" --migrate

# Account operations
dotnet run --project tools/Trex.Admin -- unlock       --tenant default --email admin@example.com
dotnet run --project tools/Trex.Admin -- issue-reset  --tenant default --email user@example.com
dotnet run --project tools/Trex.Admin -- disable      --tenant default --email user@example.com
dotnet run --project tools/Trex.Admin -- enable       --tenant default --email user@example.com

# Agent keys (plaintext shown once, at creation/rotation)
dotnet run --project tools/Trex.Admin -- agent-key create  --tenant default --name scan-agent --capability ReadEvidence --capability RunEngagement
dotnet run --project tools/Trex.Admin -- agent-key list    --tenant default
dotnet run --project tools/Trex.Admin -- agent-key rotate  --tenant default --id <guid>
dotnet run --project tools/Trex.Admin -- agent-key revoke  --tenant default --id <guid>
```

Reset tokens expire after 30 minutes, are stored only as hashes, and redeeming one
revokes all of the account's sessions. Agent-key capabilities are least-privilege —
grant only what the agent needs (see
[MCP Agent Integration](MCP-Agent-Integration.md)).
