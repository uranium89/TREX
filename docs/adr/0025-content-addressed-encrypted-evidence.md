# ADR 0025: Content-addressed, encrypted tool evidence

- Status: Accepted
- Date: 2026-12-11
- Issue: #32

## Context

Findings and reports must be traceable to captured tool traffic. Evidence needs integrity
metadata, encryption at rest, redaction before persistence, bounded size, and explicit
completeness so a partial capture is never mistaken for a complete one.

## Decision

- `EvidenceRecord` links immutable request/response content references to tenant,
  engagement, worker, tool id/version, action, correlation, target, and capture time.
- Bodies are redacted (JSON-aware key redaction plus known secret-shape patterns), bounded
  to a configurable maximum, hashed with SHA-256 over the stored **redacted plaintext**, and
  encrypted with AES-256-GCM.
- `EvidenceBlobStore` is content-addressed by tenant + digest and idempotent; the catalog
  stores ciphertext, key id, plaintext length, and timestamp.
- `EvidenceCaptureService` sets one of `Complete`, `Redacted`, `Truncated`, `Partial`, or
  `Failed`. Redaction/truncation are explicit; a complete record requires both request and
  response references.
- A content-encryption/storage failure persists a `Failed` record with a reason and returns
  an outcome that is not complete. If the failure record cannot be persisted, the service
  throws `EvidenceCaptureException` so the dispatcher audits a failed capture.
- `AesGcmEvidenceProtector` uses platform `AesGcm`; missing or invalid key material fails at
  composition. Each reference carries a `KeyId` so rotation can keep old content readable.
- `PersistentToolEvidenceCapture` adapts the production service to
  `IToolEvidenceCapture`; the governed dispatcher passes raw arguments/output and worker /
  correlation identity.
- The local-lab adapter remains explicitly non-production.

## Consequences

- Evidence is tamper-evident: decrypting with the wrong key/AAD or flipping ciphertext
  fails integrity verification.
- Hashes refer to redacted content, so reviewers can verify what was actually stored while
  the original secrets are not recoverable from TREX.
- Retention/deletion and broader redaction policy are extended in #35/#41.
- Production composition must supply a 32-byte key through a secret store; without it the
  evidence pipeline fails closed.

## Verification

- `EvidenceCaptureServiceTests` covers redaction, encryption, hash integrity, truncation,
  failure visibility, content addressing, and key failure.
- `EvidenceRepositoryTests` verifies PostgreSQL round-trip, idempotent blobs, and tenant
  isolation.
