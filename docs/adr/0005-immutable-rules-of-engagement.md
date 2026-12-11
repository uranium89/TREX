# ADR 0005: Immutable, versioned Rules of Engagement

- Status: Accepted
- Date: 2026-12-11
- Issue: #15, threat-model decision tracker #62

## Context

No assessment work may run without explicit authorization. The authorization must be
reviewable, bound to a signed document, and impossible to silently change after approval.
An edit-in-place model would let a previously approved engagement acquire broader scope,
longer windows, or destructive permissions without a new review.

## Decision

- Store each Rules of Engagement version in `rules_of_engagement`, keyed by
  `(tenant_id, engagement_id, version)` with a stable `id`.
- A version records the authorizing party, SHA-256 document hash, signature metadata,
  validity window, time zone, allowlist/denylist, permitted action classes, and rate limits.
- Drafts are mutable only by creating a new version. The domain exposes no setters for
  approved content; `Approve` moves Draft to Approved and records approver, time, and
  correlation ID. `Supersede` moves Approved to Superseded without changing content.
- Only one draft may exist per engagement. A new draft after approval is an amendment with
  `amends_version` pointing at the prior version and a new approval requirement.
- `RoeService.ApproveAsync` supersedes the previous approved version, then approves the new
  one. Default-deny applies if the process fails between those operations: no version is
  current until approval is committed.
- `RulesOfEngagement` implements `IEngagementAuthorization`. Draft and Superseded versions
  always return `IsValidAt == false`, so engagement Start/Resume cannot consume them.
- Validation rejects malformed hashes, unknown time zones, non-increasing windows, empty
  action/rate lists, duplicate rules/limits, invalid domain/CIDR/port representations, and
  rules that appear in both allow and deny lists.
- Content is persisted as explicit JSON DTOs in text columns. This keeps the domain free of
  persistence attributes; the data is rehydrated through domain factories.

## Consequences

- Every scope/policy change requires a new reviewed version. Audit history records creation,
  approval, and supersession.
- Denylist precedence and DNS-rebinding-resistant decisions are implemented by #16. This ADR
  only defines the authorized inputs.
- Approval workflow/self-approval prevention and per-action approval are #17/#51.
- Rate limits are recorded here but enforcement is #17/#31.
- `rules_of_engagement` has no foreign key to `engagements` yet; the application checks
  engagement existence/state. Tenant isolation is not enforced at the database level until
  #38; do not expose cross-tenant reads.

## Verification

- Unit tests cover missing/invalid authorization fields, hash/time-zone/window validation,
  scope parsing, allow/deny contradictions, duplicate rules, approval state transitions,
  amendments, supersession, and the "draft cannot authorize Running" invariant.
- Service tests cover version assignment, pending-draft rejection, audit ordering,
  supersession, and authorization lookup by time.
- PostgreSQL tests cover JSON round-trip fidelity, approval persistence, current-approved
  lookup, tenant scoping, and optimistic concurrency.
