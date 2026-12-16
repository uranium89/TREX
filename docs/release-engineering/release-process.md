# Signed release process

This runbook describes the repeatable release pipeline for `v*` tags. It is implemented in
[`.github/workflows/release.yml`](../../.github/workflows/release.yml) and verified locally by
[`deploy/docker/smoke.sh`](../../deploy/docker/smoke.sh).

**Do not create a tag, publish a release, or push a `release/` branch without explicit human
approval.** The agent may prepare and merge the pipeline code.

## Pipeline stages

1. **Candidate build.** Build the API image from `Dockerfile` and the web image from
   `Dockerfile.web` with digest-pinned base images.
2. **Vulnerability gate.** Trivy scans both candidates for OS and library vulnerabilities.
   Fixable `CRITICAL` and `HIGH` findings fail the build. Unfixed findings are reported by a
   separate non-blocking scan and need a time-bound risk acceptance.
3. **SBOM.** Syft generates `trex-api.spdx.json` and `trex-web.spdx.json` (SPDX JSON).
4. **Deployment verification.** The candidate API and web images are installed against a
   disposable PostgreSQL database, restarted with volumes preserved, and checked for data
   continuity. A governance engagement created before the restart must remain readable;
   migration history must exist.
5. **Publish (tag only).** Push the exact scanned candidate images under the release and
   `sha-<revision>` tags, attest the SPDX SBOMs, then sign both digests and SBOMs with
   keyless cosign. A release manifest and GitHub release are published with both SBOMs and
   signatures.

`workflow_dispatch` is a dry run: it performs stages 1–4 and uploads the SBOM/evidence, but
does not push an image, sign, or create a release.

## Versioning and tags

- Release tags use `vMAJOR.MINOR.PATCH` (for example `v0.2.0`).
- The tag must point at a commit on `main` that passed required CI. The release workflow's
  preflight job enforces both (ancestor of `main` and a successful `CI` push run).
- The Helm chart version is independent and is bumped when chart templates/values change.
- Both images are also tagged `sha-<full source revision>` for traceability.

## Vulnerability thresholds and exceptions

| Severity | Policy |
| --- | --- |
| Critical (fix available) | Blocks release. |
| High (fix available) | Blocks release. |
| Critical/High (no fix) | Reported; requires a time-bound risk acceptance before release. |
| Medium/Low | Reported; triage before GA, not an automatic blocker. |

Exceptions go in [`.trivyignore.yaml`](../../.trivyignore.yaml) with the CVE id, statement,
and `expired_at` date. An exception must name an owner in the release issue or PR and must be
approved by the security owner. Expired exceptions fail the scan. Do not use a blanket
severity ignore.

## Verification instructions

Replace `vX.Y.Z` with the release tag.

```sh
TAG=vX.Y.Z

# 1. Verify the keyless API and web signatures.
API_IMAGE=ghcr.io/uranium89/trex
WEB_IMAGE=ghcr.io/uranium89/trex-web
API_DIGEST="$(crane digest "${API_IMAGE}:${TAG}")"
WEB_DIGEST="$(crane digest "${WEB_IMAGE}:${TAG}")"
cosign verify \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/${TAG}" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "${API_IMAGE}@${API_DIGEST}"
cosign verify \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/${TAG}" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "${WEB_IMAGE}@${WEB_DIGEST}"

# 2. Verify the SBOM attestations attached to both digests.
cosign verify-attestation \
  --type spdxjson \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/${TAG}" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "${API_IMAGE}@${API_DIGEST}"
cosign verify-attestation \
  --type spdxjson \
  --certificate-identity "https://github.com/uranium89/TREX/.github/workflows/release.yml@refs/tags/${TAG}" \
  --certificate-oidc-issuer https://token.actions.githubusercontent.com \
  "${WEB_IMAGE}@${WEB_DIGEST}"

# 3. Verify the SBOM signatures and digests from release-manifest.json.
cosign verify-blob \
  --certificate trex-api.spdx.pem \
  --signature trex-api.spdx.sig \
  trex-api.spdx.json
cosign verify-blob \
  --certificate trex-web.spdx.pem \
  --signature trex-web.spdx.sig \
  trex-web.spdx.json
sha256sum trex-api.spdx.json trex-web.spdx.json   # compare with release-manifest.json
```

Deploy by digest, not by tag:

```sh
# Helm (API)
helm upgrade --install trex deploy/helm/trex \
  --set image.repository=ghcr.io/uranium89/trex \
  --set image.digest="sha256:..." \
  --set existingSecret=trex-secrets

# Docker Compose (API + web)
export TREX_API_IMAGE="ghcr.io/uranium89/trex@sha256:..."
export TREX_WEB_IMAGE="ghcr.io/uranium89/trex-web@sha256:..."
docker compose --profile ui up -d --no-build
```

## Upgrade and rollback

1. Back up PostgreSQL and the encrypted archive/evidence store. Retain the KMS wrapping keys
   for the same window.
2. Review the release notes for migration warnings.
3. Install the new digest with `helm upgrade --install` (rolling update, `maxUnavailable: 0`).
4. Verify `/health`, an audit-chain check, a sample evidence bundle signature, tenant
   isolation, and an archive restore.
5. Roll back the image with `helm rollback trex` if the schema change is backward compatible.
   Otherwise restore the database snapshot and then roll back. Never run concurrent
   migrations; the startup migrator uses a PostgreSQL advisory lock.

## Release notes

The workflow renders `docs/release-engineering/release-notes-template.md` with the version,
revision, and signed API/web image references. The release includes the manifest, both SPDX
SBOMs, signatures, and certificates. Add product-specific highlights and migration warnings to the release PR before
tagging; do not claim a certification or an untested availability target.

## Base image and dependency updates

- Base images are pinned by manifest-list digest in `Dockerfile`. Update them deliberately,
  rebuild, re-scan, and record the new digests in the release PR.
- The runtime stage applies pinned Ubuntu security updates for packages newer than the base
  layer. When a pocket drops an old version, the build fails closed; update the pin and
  re-scan in the same change.
- NuGet versions are pinned centrally and restored with `--locked-mode`.
- GitHub Actions are pinned to full commit SHAs with a release-tag comment.
