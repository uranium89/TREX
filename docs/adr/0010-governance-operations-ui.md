# ADR 0010: Governance operations UI and API boundary

- Status: Accepted
- Date: 2026-12-11
- Issue: #51

> Superseded in part by [ADR 0046](0046-decoupled-ant-design-frontend.md) (Blazor UI replaced by React + Ant Design SPA).

## Context

Operators need to create engagements, author and approve RoE drafts, configure action policy,
review approvals, and stop work. The server must remain the authority for every state change.
The M1 milestone has no OIDC/RBAC yet (#37), but the UI/API must not pretend that client
affordances are authorization.

## Decision

- Add a governance HTTP API under `/api/governance` and a Blazor Server workspace under
  `/engagements` and `/templates`.
- The API maps domain records to presentation contracts that omit RoE document hashes,
  signature metadata, credentials, and raw target payloads. RoE content is submitted in
  request bodies, never URLs.
- A temporary actor filter requires `X-Actor-Id` and `X-Tenant-Id` (default tenant
  `default`). This is a development identity, explicitly documented as insecure until #37.
  The API rejects missing identity and maps expected failures to stable 400/403/404/409/503
  responses.
- The UI calls the API through a typed `GovernanceApiClient`. It never writes to browser
  storage, does not log payloads, and keeps only engagement ids and a numeric audit limit in
  URLs.
- Lifecycle buttons are state-aware but never trusted: every action goes through the API and
  domain state machine. Pause/resume/complete/abort use a two-step confirmation.
- Approved RoE rows are read-only. Draft approval is hidden when the current actor created
  the draft, and the API/domain rejects self-approval regardless.
- The approval queue shows requester, action/class, target, reason, and expiry. Self-approval
  is hidden and rejected.
- Loading, empty, error, and success states use semantic alerts/status regions; tables have
  captions and column headers; the layout is responsive and keyboard focus is visible.

## Consequences

- The API is not safe to expose publicly until #37 replaces the header identity with OIDC,
  roles, and tenant resolution.
- The UI is a thin, replaceable presentation layer. Adding SSO later changes the identity
  source, not the governance services.
- UI actions can be stale; the API returns 409 for invalid transitions and the page reloads
  current state on the next read.
- The approval queue is per engagement in M1. A cross-engagement queue can be added when
  worker-generated approval requests exist (#25/#27).

## Verification

- `Trex.Api.Tests` hosts the real API against PostgreSQL and covers the full lifecycle,
  RoE approval, self-approval denial, policy configuration, stop/global stop, scope denial,
  missing identity, and template listing.
- The Blazor host builds with no analyzer warnings; Razor markup includes labels, semantic
  tables, `aria-live` status, `role="alert"` errors, skip navigation, and responsive CSS.
