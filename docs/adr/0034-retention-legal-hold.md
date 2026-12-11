# ADR 0034: Tenant retention and legal-hold controls

- Status: Accepted
- Date: 2026-12-11
- Issue: #41

## Context

Tenant data cannot be kept forever, but deletion must never override an active investigation
or legal hold. Expiry must be scheduled, idempotent, tenant-scoped, and auditable.

## Decision

- Add `RetentionPolicy` with conservative defaults for evidence, findings, and completed
  engagements; tenant changes are validated and audited.
- Add `LegalHold` with tenant or engagement scope, reason, placer, and release metadata.
- `RetentionService.RunAsync`:
  - skips a tenant with a tenant-wide hold (audited);
  - excludes engagements with active holds;
  - deletes expired evidence, finding links/retests/findings, and completed/aborted
    engagements;
  - is idempotent and audits counts.
- Persist policies/holds in `retention_policies` and `legal_holds`.
- Document that audit entries are not deleted (hash-chain integrity) and that shared evidence
  blobs need a follow-up GC. Key destruction is controlled by the KMS runbook.

## Consequences

- A scheduler can call the run repeatedly without double deletion.
- Holds are explicit and reversible; release is audited.
- Expired evidence metadata is removed while shared blobs may remain until GC.
- Audit retention is an archival concern, not row deletion.

## Verification

- `RetentionServiceTests`: boundary, idempotency, tenant-wide hold skip/release, engagement
  hold exclusion, policy validation/audit, tenant separation.
- Migration history includes `AddRetentionAndLegalHolds`.
