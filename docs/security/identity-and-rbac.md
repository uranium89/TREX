# OIDC sign-in and RBAC

## OIDC configuration

Configure the API through environment/secret settings:

```text
Oidc__Authority=https://idp.example.com/tenant
Oidc__Audience=trex-api
Oidc__Issuer=https://idp.example.com/tenant   # optional if discovery provides it
Oidc__RequireHttpsMetadata=true
```

The API validates ID tokens with platform JWT libraries, authority discovery/JWKS, and
checks issuer, audience, lifetime, and signature. It does not trust unverified claims.

Required claims:

- `sub` — stable user id.
- `trex_tenant` (or `tenant_id`/`tid`) — tenant id.
- `roles` (or `role`) — one or more of `Admin`, `EngagementLead`, `Operator`, `Reviewer`,
  `Auditor`. Unknown values are ignored; no recognized role denies sign-in.

`POST /auth/oidc/exchange` accepts `{ "idToken": "..." }`, sets an HttpOnly, Secure,
SameSite=Lax session cookie (no token in the response body), and returns user roles/
capabilities. `POST /auth/logout` revokes the server-side session. Sessions expire and are
revoked server-side; the cookie carries only an opaque random token whose SHA-256 is stored.

The header-based identity (`X-Actor-Id`/`X-Tenant-Id`) is a development fallback controlled
by `Auth:AllowHeaderFallback`. It is **disabled by default**; only local Development and test
hosts opt in. Production must keep it `false` and use OIDC/session identity. See
[ADR 0043](../adr/0043-fail-closed-header-identity.md).

## Roles

| Role | Capabilities |
|------|--------------|
| Admin | All |
| EngagementLead | Manage engagements, run, approve, verify findings, redacted evidence, export, reports, audit |
| Operator | Run, redacted evidence, reports |
| Reviewer | Approve, verify findings, redacted evidence, export, reports, audit |
| Auditor | Redacted evidence, export, reports, audit (read-only) |

Raw evidence access is restricted separately to configured actor ids (#35).

## Separation of duties

`ApprovalRequest.Approve` and `SeparationOfDuties` reject an approver who is the requester,
even if the role allows approvals. This is enforced server-side, not in the UI.

## Applying authorization

`CapabilityEndpointFilter` enforces a required capability for an endpoint and returns 401
for unauthenticated callers and 403 for missing capabilities. Apply it (or an equivalent
filter) to every new endpoint; do not rely on UI hiding.

## Service accounts (MCP agents)

External AI agents authenticate to the MCP server with tenant-scoped, capability-bound machine
API keys (`Authorization: Bearer <key>`). A key maps to a fixed subset of `Capability` (not a
role), is stored only as a SHA-256 hash, is shown once at creation/rotation, and is revocable.
Agent actions are attributed to a `ServiceAccount` actor in the audit trail. Keys are managed
from `/system/agent-keys` and `Trex.Admin agent-key` behind `ManageIntegrations`. See
[operations/mcp-server.md](../operations/mcp-server.md).
