# ADR 0029: Signed, portable evidence bundles

- Status: Accepted
- Date: 2026-12-11
- Issue: #36

## Context

Customers and reviewers need to validate evidence outside TREX without trusting the agent,
the database, or the service. The package must be portable, tamper-evident, and honest about
redacted/truncated content.

## Decision

- `EvidenceBundleService` exports a ZIP with:
  - a versioned manifest (schema 1) containing engagement metadata, evidence SHA-256/length/
    capture status, file paths, finding references, limitations, and key id;
  - redacted evidence bodies under `evidence/`;
  - a detached `signature.json` over the exact manifest bytes.
- Sign with platform ECDSA P-256 (`ES256`) using a managed/private key loaded from the secret
  store. No custom signature scheme is implemented.
- `EvidenceBundleVerifier` validates safe entry paths, duplicates, manifest version,
  signature/key id, evidence hashes, and finding references. Redacted/truncated evidence is
  reported as a warning, never silently treated as complete.
- The sandbox runner CLI exposes `bundles verify` with an explicit public key and key id, so
  verification does not require the service.
- Key rotation keeps verification by key id; old public keys remain available for historical
  bundles.

## Consequences

- A bundle is portable and independently verifiable; tampering with the manifest invalidates
  the signature and tampering with a body fails the hash check.
- Unsupported manifest versions are rejected rather than guessed.
- Bundles contain only redacted content; raw originals are never exported.
- Missing/truncated/redacted evidence is visible to the reviewer.

## Verification

- `EvidenceBundleTests` covers valid bundles, redacted/truncated warnings, evidence
  tampering, missing entries, manifest tampering, unsupported schema versions, and
  mismatched/rotated keys.
- `bundles verify` exits non-zero on any verification error.
