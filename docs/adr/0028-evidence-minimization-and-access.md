# ADR 0028: Evidence minimization and privileged access

- Status: Accepted
- Date: 2026-12-11
- Issue: #35

## Context

Evidence can contain credentials and personal data. Storing or displaying it without
minimization would violate the product's privacy and safety invariants. Access to sensitive
evidence must be explicit, least-privileged, and audited.

## Decision

- Extend redaction with personal-data shapes (email, SSN, payment-card shapes) for both
  evidence bodies and logs/structured attributes.
- Add JSON key redaction for PII fields.
- Provide an exact-value allowlist for known false positives; allowlisting is explicit,
  reviewed configuration.
- Never retain the unredacted original. Redaction is irreversible before hashing/encryption.
- `EvidenceAccessService` is the only read path:
  - redacted reads are allowed for authenticated actors;
  - `Raw` reads require `EvidenceAccessOptions.RawAccessActorIds`;
  - every read/denial is audited with actor, evidence id, direction, level, and status;
  - audit failure fails closed.
- Access revocation is configuration-driven: remove the actor and reload; no cached content.
- Logs, metrics, errors, and previews use only redacted content and generic error messages.

## Consequences

- Investigators cannot recover original secrets from TREX, even with elevated access.
- False positives require an explicit allowlist entry; otherwise content is redacted.
- Retention/deletion and key destruction are implemented with #41; until then infrastructure
  retention applies.
- Role-based raw access is refined by #37's RBAC model.

## Verification

- `EvidenceCaptureServiceTests`: PII redaction and allowlisted false positives.
- `EvidenceAccessServiceTests`: redacted/raw authorization, audit, denial, and no content in
  audit reasons.
- `SensitiveDataRedactorTests`: PII redaction in logs.
