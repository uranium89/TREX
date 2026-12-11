# ADR 0004: Engagement lifecycle aggregate

- Status: Accepted
- Date: 2026-12-11
- Issue: #14

## Context

Authorization rules must be testable without a database, UI, or model provider. Persistence
and UI state must never become the authority for whether an engagement may run.

## Decision

- Model engagements as a domain aggregate with states `Draft`, `PendingApproval`, `Approved`,
  `Running`, `Paused`, `Completed`, and `Aborted`.
- Keep the transition table in `EngagementStateMachine`. There are no public state setters.
  An undocumented action throws `InvalidEngagementTransitionException` and leaves the
  aggregate unchanged.
- Increment a `Version` concurrency token on every accepted transition. Persistence rejects a
  stale save with `EngagementConcurrencyException`; callers reload and re-evaluate instead of
  retrying blindly.
- Require an `IEngagementAuthorization` for `Start` and `Resume`. The authorization must be
  valid at the transition instant. Issue #15 supplies the immutable approved Rules of
  Engagement implementation.
- Record every accepted transition in memory with actor, actor category, timestamp,
  correlation ID, reason, and version. `EngagementService` writes an audit entry before saving
  the state change, so audit failure blocks the transition.
- `Completed` and `Aborted` are terminal. Repeating an action, including an abort, is
  rejected rather than treated as a silent no-op.

## Consequences

- The domain enforces the "no Running without a valid authorization" invariant even if a
  caller bypasses the application service.
- Time-window expiry while `Running` and the five-second stop propagation are owned by #18;
  this aggregate only rejects transitions that occur outside the authorization window.
- Approval identity, self-approval prevention, and action policy are added by #17/#51.
- Persisted engagements do not reconstruct transition history; the audit trail is the
  authoritative decision history.

## Verification

- Unit tests cover every allowed and forbidden state/action pair, terminal states, repeated
  requests, missing/expired/future authorization, and accepted transition metadata.
- A randomized action-sequence test asserts the aggregate never leaves the documented graph.
- PostgreSQL integration tests cover round-trip persistence, tenant scoping, and optimistic
  concurrency.
