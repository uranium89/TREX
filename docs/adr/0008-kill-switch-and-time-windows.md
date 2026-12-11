# ADR 0008: Durable kill switch and RoE time-window enforcement

- Status: Accepted
- Date: 2026-12-11
- Issue: #18

## Context

An engagement must stop immediately when an operator aborts it or the approved window
expires. A stop held only in memory would disappear on restart, and a worker or model must
never be able to clear a stop. New work must not start outside the window or while a stop is
active.

## Decision

- Persist stop state in `stop_states`, keyed by `(tenant_id, scope, engagement_id)`.
  Global stops use `tenant_id = "*"`, `scope = Global`, and `Guid.Empty`; global stops are
  deliberately platform-wide, not per-tenant.
- Stops accept Human or System actors. Rules and models are rejected. Clearing requires a
  Human actor. Repeated stops remain stopped and update the reason/revision.
- `KillSwitchService` order is: audit the stop, persist the stop, then fan out cancellation.
  If persistence fails, the local cancellation still runs in `finally`, and the failure is
  surfaced. A restart therefore blocks new work from durable state; a failed persistence
  leaves no durable stop and must be retried.
- `InMemoryWorkCancellationRegistry` tracks active leases per work id and engagement. A
  global stop marks the registry so leases created afterwards are immediately cancelled.
- `WorkGate` registers a lease **before** checking stop state and the RoE window. It
  re-checks cancellation after each await. This closes the race where a stop occurs between
  the check and registration.
- Outside the window: future windows are blocked without stopping; an expired window calls
  the system-actor stop path so active leases are cancelled and the stop is durable.
- Every lease starts an expiry watchdog. At `ValidUntilUtc` it stops the engagement with the
  system actor. If that stop or its audit fails, the watchdog at least cancels local work.
  Watchdogs are cancelled when the lease is disposed.
- `InMemoryWorkCancellationRegistry` is in-process. Planner/worker/sandbox hosts must register
  their work through `WorkGate`; the durable stop state is the cross-restart authority.

## Consequences

- The five-second stop requirement is met for work that holds a `WorkLease`; cancellation is
  synchronous fan-out. Actual planner/worker/sandbox implementations arrive in M2/M3 and must
  honor the token.
- Clearing a global stop requires a human even though a global stop is platform-wide.
- Audit failure prevents a stop from starting. If the audit store is unavailable, the
  operator sees the failure and must retry; the system does not silently proceed.
- Stop state does not automatically expire. A human clear is required to resume work.
- There is no API yet; #51 exposes stop controls and current-state feedback.

## Verification

- Domain tests cover actor restrictions, global/engagement scope validation, repeated stops,
  human-only clears, and inactive clears.
- Service tests cover durable persistence, audit records, global/engagement cancellation,
  idempotent stops, and audit-failure blocking.
- `WorkGate` tests cover allowed dispatch, stop propagation under five seconds, missing,
  future, and expired windows, expiry-watchdog cancellation, restart blocking from durable
  state, and stop-before-dispatch races.
- PostgreSQL tests cover round-trip persistence, clear durability, and concurrent stop
  updates.
