# TREX __VERSION__

Released from source revision `__REVISION__`.

## Artifacts

- API image: `__API_IMAGE__`
- Web image: `__WEB_IMAGE__`
- SBOMs: `trex-api.spdx.json`, `trex-web.spdx.json` (SPDX JSON, signed)
- Manifest: `release-manifest.json`

## Verification

```sh
cosign verify \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/__VERSION__" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "__API_IMAGE__"
cosign verify \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/__VERSION__" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "__WEB_IMAGE__"

cosign verify-attestation \
  --type slsaprovenance \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/__VERSION__" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "__API_IMAGE__"

cosign verify-blob \
  --certificate trex-api.spdx.pem \
  --signature trex-api.spdx.sig \
  trex-api.spdx.json
cosign verify-blob \
  --certificate trex-web.spdx.pem \
  --signature trex-web.spdx.sig \
  trex-web.spdx.json
```

See `docs/release-engineering/release-process.md` for full verification, upgrade, and
rollback steps.

## Upgrade notes

- Back up PostgreSQL and encrypted evidence/archive storage before upgrading.
- Deploy by image digest, not the mutable tag.
- Docker Compose: set `TREX_API_IMAGE` and `TREX_WEB_IMAGE` to the signed digests; Helm uses
  the API digest.
- Review migration warnings and run the documented rollback path if a schema change is not
  backward compatible.

## Known issues and residual risk

- Add release-specific known issues here before tagging.
- This release does not claim SOC 2, ISO 27001, or OWASP ASVS certification. Compliance
  mappings are documentation of controls and evidence, not an attestation.
