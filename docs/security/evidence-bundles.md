# Signed evidence bundles

A bundle is a ZIP containing redacted evidence, a versioned manifest, and a detached
signature. It can be verified without access to TREX or the database.

## Layout

```
manifest.json
signature.json
evidence/<evidence-id>-<Request|Response>.txt
```

`manifest.json` (schema version 1) contains the bundle id, creation time, tenant/engagement,
evidence entries (id, direction, content type, SHA-256 of the exported bytes, length, capture
status, file path), finding entries (status, score, CWE, asset, evidence references), the
signing key id, algorithm (`ES256`), and limitations (redacted/truncated/missing content).

`signature.json` contains `keyId`, `algorithm`, and the base64 ECDSA P-256 SHA-256 signature
over the exact `manifest.json` bytes.

## Verification

```sh
dotnet run --project src/Trex.Sandbox.Runner -- bundles verify \
  --bundle engagement.zip \
  --key-id evidence-key-2026-01 \
  --public-key "$(cat evidence-key.pub.pem)"
```

The verifier:

1. rejects unsafe/duplicate/missing ZIP entries;
2. validates the manifest schema version;
3. verifies the detached signature with the configured key id;
4. checks every evidence file's SHA-256;
5. checks that finding evidence references exist;
6. reports redacted/truncated content and any missing entries as warnings/errors.

Exit code is `0` only when the bundle is valid.

## Key management

- Signing uses platform ECDSA P-256; no custom signature scheme.
- The private key is loaded from the secret store as PKCS#8 PEM and never logged.
- Retain public keys by key id so old bundles can be verified after rotation. A bundle is
  valid only when verified with the key id recorded in its manifest.
- Deleting a private key does not invalidate existing bundles as long as the matching public
  key remains available.

## Limitations

Bundles contain only redacted content. Original secrets are never retained. A bundle with
redacted or truncated evidence is valid but explicitly marked in the manifest so reviewers do
not mistake it for a complete capture.
