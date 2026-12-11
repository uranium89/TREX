# Secrets management and encryption at rest

## Envelope encryption

TREX uses envelope encryption:

1. A random 256-bit data key encrypts the payload with AES-256-GCM and associated data.
2. A key-wrapping provider (KMS or local KEK) wraps the data key.
3. The envelope stores the wrapping key id, wrapped key, nonce, tag, and ciphertext.

Plaintext data keys are zeroed after use. Decryption failures are reported as
`EnvelopeEncryptionException` without including key material or response bodies.

## Providers

- `AesKekWrappingKeyProvider` — local development/test provider with one or more 32-byte
  keys and an active key id. Configure keys through the secret store, never source.
- `VaultTransitWrappingKeyProvider` — HashiCorp Vault Transit adapter. Vault wraps/unwraps
  the data key; TREX never receives the KEK. The token is sent only in `X-Vault-Token` and is
  never logged or included in errors.

## Rotation and key loss

- New envelopes use the provider's active key id.
- Old envelopes remain decryptable while their wrapping key is retained.
- `SecretService.RotateAsync` decrypts and re-encrypts a secret with the active key without
  exporting plaintext.
- If a wrapping key is lost, affected secrets/evidence are unrecoverable; the failure is
  explicit. Retain historical keys for the retention window, then destroy them deliberately.

## Secret store

`SecretService` stores tenant-scoped integration credentials encrypted with envelope
encryption in the `secrets` table. Read/write/rotate/delete require the
`ManageIntegrations` capability, tenant context, and are audited (`secret.read`,
`secret.written`, `secret.rotated`, `secret.deleted`, failures) without values. Operators
and auditors cannot read integration credentials.

## Evidence at rest

Evidence bodies use AES-256-GCM with a configured key id and associated data binding. The
same rotation principle applies: retain the old key id to read historical evidence. A future
KMS-backed evidence protector can reuse `IEnvelopeEncryptionService`.

## Verification

- `EnvelopeEncryptionTests`: encrypt/decrypt, rotation with old/new keys, wrong AAD, missing
  key, invalid key material.
- `VaultTransitWrappingKeyProviderTests`: wrap/unwrap, token header, KMS failure without
  response leakage.
- `SecretServiceTests`: encrypted-at-rest secrets, capability denial, cross-tenant denial,
  rotation, missing secret, audit.
