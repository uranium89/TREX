# ADR 0019: Runtime graph, coverage, and activity view

- Status: Accepted
- Date: 2026-12-11
- Issue: #52

> Superseded in part by [ADR 0046](0046-decoupled-ant-design-frontend.md) (Blazor UI replaced by React + Ant Design SPA).

## Context

Operators need a truthful view of intents, worker state, assets, exploration relationships,
coverage, and recent activity. The view must not expose unauthorized data or imply coverage
that evidence does not support.

## Decision

- Add read-only HTTP views under `/api/governance/engagements/{id}`:
  - `graph` (assets, asset edges, exploration nodes/edges, anchors);
  - `coverage` (goals/assets with Explored/Unexplored/Denied/Unknown and `IsComplete=false`);
  - `intents` (kind, goal, target/action, status, worker, attempts);
  - `traces` (bounded, redacted, retention-aware activity; detail by trace id).
- All reads use the existing caller/tenant filter and tenant/engagement-scoped repositories.
  Cross-engagement selection returns empty/not-found; no payloads or credentials are exposed.
- Add a Blazor runtime page at `/engagements/{id}/runtime`, linked from engagement detail.
  It presents coverage counts and evidence-bound notes, intent/worker state, asset/exploration
  tables with typed relationships and anchors, and recent trace excerpts. A trace detail opens
  only through an authorized API call and is labelled as untrusted data.
- The page explicitly says coverage is partial/stale/evidence-bound and never claims
  completeness. Large lists show a bounded subset with a count note and scrollable tables.
- Loading, empty, error, stale/refresh, keyboard focus, table captions/headers, `aria-live`
  status, and responsive CSS are implemented.
- No sensitive values are put in URLs; only engagement/trace ids and a numeric limit are used.

## Consequences

- Operators can inspect progress without treating graph/trace content as instructions.
- The view is server-authoritative for all data; UI actions remain separate governance calls.
- Role-based redaction is deferred to OIDC/RBAC (#37); current M1 identity is tenant-scoped
  only. Do not expose externally until #37.
- Large-graph visual layout is table/relationship-based with bounded rows; a dedicated canvas
  renderer can be added later.

## Verification

- API tests seed deterministic graph/intent data and verify graph/coverage/intent reads,
  partial coverage, and cross-tenant empty results.
- Trace tests cover tenant scoping, redaction, retention, pagination, and untrusted framing.
- The Blazor host builds with no analyzer warnings; markup uses semantic tables, captions,
  status/alert regions, labels, and responsive styles.
