# TREX __VERSION__

Released from source revision `__REVISION__`.

## Artifact

- Image: `__IMAGE__`
- SBOM: `trex-api.spdx.json` (SPDX JSON, signed)
- Manifest: `release-manifest.json`

## Verification

```sh
cosign verify \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/__VERSION__" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "__IMAGE__"

cosign verify-attestation \
  --type slsaprovenance \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/__VERSION__" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "__IMAGE__"

cosign verify-blob \
  --certificate trex-api.spdx.pem \
  --signature trex-api.spdx.sig \
  trex-api.spdx.json
```

See `docs/release-engineering/release-process.md` for full verification, upgrade, and rollback steps.

## Upgrade notes

- Back up PostgreSQL and encrypted evidence/archive storage before upgrading.
- Deploy by image digest, not the mutable tag.
- Review migration warnings and run the documented rollback path if a schema change is not
  backward compatible.

## Known issues and residual risk

- Add release-specific known issues here before tagging.
- This release does not claim SOC 2, ISO 27001, or OWASP ASVS certification. Compliance
  mappings are documentation of controls and evidence, not an attestation.
