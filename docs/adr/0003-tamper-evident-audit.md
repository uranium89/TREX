# ADR 0003: Tamper-evident audit trail

- Status: Accepted
- Date: 2026-12-11
- Issue: #19, threat-model decision tracker #62

## Context

Governance decisions, scope checks, approvals, state transitions, and tool calls must be
reconstructable after the fact. An attacker who gains database access must not be able to
silently rewrite or remove evidence of an authorization decision. Audit writes are on the
safety-critical path: an action that cannot be audited must not run.

## Decision

- Store audit entries in PostgreSQL in `audit_entries`, keyed by `(tenant_id, sequence)`.
- Hash-chain each tenant's entries with SHA-256. Every entry covers its tenant, sequence,
  engagement, actor, category, action, timestamp, correlation ID, outcome, reason, and the
  previous entry hash. The first entry links to `GENESIS`.
- Serialize appends per tenant inside a transaction using
  `pg_advisory_xact_lock(hashtext(tenant_id))`. This prevents concurrent writers from
  branching the chain without a global bottleneck.
- Enforce append-only behavior in the database with `BEFORE UPDATE OR DELETE` and
  `BEFORE TRUNCATE` triggers. The application exposes no update or delete operation.
- Verify by reading the tenant chain in sequence order and checking contiguous sequences,
  tenant consistency, previous-hash links, and recomputed hashes. Verification reports the
  first invalid sequence and a reason.
- Redact common credential forms before persistence, bound field sizes, and never store raw
  target payloads. Redaction is defense in depth; callers must not put secrets in audit
  fields.
- `AuditService.AppendAsync` wraps storage failures in `AuditWriteFailedException`. Callers
  performing safety-critical work append before committing and let the exception fail the
  operation.

## Consequences

- Verification is O(n) per tenant chain, which is acceptable for synchronous checks and can
  later move to scheduled integrity verification.
- Advisory-lock hashing can collide across tenants; a collision only serializes unrelated
  writers and does not weaken the chain.
- The chain detects modification, deletion, and reordering inside the table, but not a
  full-database rollback. Off-box anchoring, retention, WORM storage, and export signing
  remain follow-up work under the threat-model decisions (#32/#36, #41).
- Audit access control and tenant isolation are not implemented in M1. Do not expose audit
  reads across tenants before #38.

## Verification plan

- Unit tests cover chain construction, modification, deletion, reordering, mixed tenants,
  deterministic hashing, and redaction.
- PostgreSQL integration tests cover concurrent appends, trigger rejection of updates and
  deletes, and verifier detection when the trigger is disabled to simulate tampering.
- Reviewers must confirm that safety-critical call sites append before mutating state and
  do not catch `AuditWriteFailedException`.
