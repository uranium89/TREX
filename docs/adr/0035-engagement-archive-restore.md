# ADR 0035: Encrypted engagement archive and non-running restore

- Status: Accepted
- Date: 2026-12-11
- Issue: #56

## Context

Completed engagement records need cold storage without losing findings, evidence provenance,
or graph context. Restore must be authorized and must not resurrect a running engagement.

## Decision

- Add `ArchiveService` and a versioned `EngagementArchivePayload` containing engagement,
  findings, retests, evidence content/metadata, limitations, and graph snapshot.
- Encrypt the payload with envelope encryption bound to tenant/engagement/archive; write via
  `IArchiveStore`; read back and verify before marking `Verified`.
- Persist archive records in `engagement_archives` with status, hash, path, restore metadata,
  and failure reason.
- Restore validates tenant, schema, hash, and decryption, then creates a new **Draft**
  engagement. It is idempotent and audited.
- Legal holds block archiving; tenant/capability checks apply to archive, list, and restore.
- Source records are not deleted by archive. Failed cleanup/retry is explicit.
- Provide a local filesystem store for development/tests; production uses encrypted object
  storage.

## Consequences

- Reviewers can restore context without restoring execution authority.
- Tampering or key loss is detected and reported.
- Archive files need retention/GC and access controls independent of the source database.
- Full re-import of findings/evidence is a follow-up; restore currently provides the safe
  engagement shell plus a verifiable payload.

## Verification

- `ArchiveServiceTests`: encrypted archive, restore draft/idempotency, legal-hold block,
  tamper detection, cross-tenant/unauthorized denial, failed archive + retry.
- Migration history includes `AddEngagementArchives`.
