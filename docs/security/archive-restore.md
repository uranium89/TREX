# Engagement archive and restore

## Archive

`ArchiveService.ArchiveAsync` accepts only completed or aborted engagements, requires the
`ManageEngagements` capability and matching tenant, and honors active legal holds. It builds
a payload containing:

- engagement identity, name, state, timestamps;
- findings (including original claims and evidence references);
- retest history;
- evidence metadata and redacted content (missing items are listed as limitations);
- the asset/exploration graph snapshot.

The payload is envelope-encrypted with associated data binding tenant/engagement/archive id,
written to the configured `IArchiveStore`, read back, decrypted, and compared before the
database archive record is marked `Verified`. The source engagement is not deleted.

## Restore

Restore requires the `ManageEngagements` capability and tenant match. It verifies the
ciphertext SHA-256, decrypts, validates the manifest tenant/id/version, and creates a new
**Draft** engagement. A restored engagement cannot execute until it goes through fresh
authorization/scope/policy flows. Restore is idempotent: repeating it returns the existing
restored engagement id.

## Failures and retries

- A write/verification failure records a `Failed` archive and rethrows; retrying creates a
  new archive attempt.
- Missing/corrupt ciphertext, wrong AAD, tampered content, unsupported schema, or cross-tenant
  payload raises `ArchiveIntegrityException`.
- Access revocation is enforced by tenant/capability checks on every call.

## Local storage

`LocalFileArchiveStore` is for local development/tests/single-node deployments. Paths are
tenant-scoped and cannot escape the configured root. Production should use encrypted object
storage with the same envelope format and access controls.

## Retention

Archive files follow the tenant retention/legal-hold policy. Deleting an archive is separate
from deleting the source engagement; source cleanup is a reviewed administrative action.
