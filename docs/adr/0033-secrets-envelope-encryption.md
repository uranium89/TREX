# ADR 0033: Envelope encryption and tenant secret store

- Status: Accepted
- Date: 2026-12-11
- Issue: #39

## Context

Integration credentials and sensitive data must not be stored in plaintext. Enterprise
deployments need pluggable KMS-backed key wrapping, rotation, and explicit key-loss behavior
without exposing key material to logs or configuration files.

## Decision

- Define `IKeyWrappingProvider` and `IEnvelopeEncryptionService`.
  - Payloads use AES-256-GCM with associated data.
  - A random data key is wrapped by the provider; plaintext keys are zeroed.
- Provide a local AES-KEK provider (multi-key, active-key rotation) and a HashiCorp Vault
  Transit adapter using platform HTTP and platform crypto.
- Add `SecretService` + `secrets` table: tenant-scoped values encrypted with envelope
  encryption, capability-gated (`ManageIntegrations`), tenant-guarded, and audited without
  values. Rotation re-wraps with the active key.
- Failures are explicit and redacted; unavailable KMS and invalid key material are errors.
- Evidence remains encrypted with the existing AES-GCM protector; it can adopt the envelope
  service without changing the evidence schema.

## Consequences

- No KEK or plaintext secret is stored in source, config, logs, or ordinary tables.
- Historical keys must be retained for old envelopes; losing one makes those values
  unrecoverable.
- Vault must be reachable at runtime; failure fails closed.
- Cloud-specific adapters can implement `IKeyWrappingProvider` without changing callers.

## Verification

- Envelope rotation/decryption/failure tests.
- Vault adapter tests with a stubbed HTTP transport.
- Secret store tests for encryption at rest, RBAC, tenant isolation, rotation, and audit.
