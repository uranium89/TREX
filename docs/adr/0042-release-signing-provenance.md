# ADR 0042: Signed, provenance-backed releases

- Status: Accepted
- Date: 2026-12-12
- Issue: #50

## Context

GA requires release artifacts that operators can verify: an immutable image digest, an SBOM,
build provenance tied to the source revision and workflow, a vulnerability gate, and a tested
install/upgrade/rollback path. Tagging an image without these properties would leave operators
unable to distinguish a TREX build from a re-tagged or locally modified image.

## Decision

- Build a pinned, non-root API image from `Dockerfile` using digest-pinned .NET 10 SDK and
  ASP.NET runtime base images.
- Run the release workflow on `v*` tag pushes, with a `workflow_dispatch` dry-run that builds,
  scans, generates an SBOM, and verifies install/upgrade/rollback without publishing.
- Block on fixable `CRITICAL` and `HIGH` image vulnerabilities. Unfixed findings are reported
  and require a documented, time-bound exception; exceptions live in `.trivyignore.yaml`.
- Generate an SPDX image SBOM and push provenance/SBOM attestations with BuildKit
  (`provenance: mode=max`, `sbom: true`).
- Sign the image digest and SBOM with keyless cosign using GitHub OIDC. The signing identity
  is the release workflow at the tag ref; no long-lived signing key is stored in the repo.
- Publish a `release-manifest.json` containing the source revision, workflow run, image
  digest, SBOM digest/signature, and verification commands. Attach the manifest and SBOM to
  the GitHub release.
- Verify a clean install, image upgrade, and rollback with the release-verification Compose
  stack and a disposable PostgreSQL database before publishing.
- The Helm chart accepts `image.digest` so production deployments can use the signed digest
  instead of a mutable tag.
- The agent may merge this pipeline code but must not create a release tag or GitHub release
  without explicit human approval.

## Consequences

- Release trust is anchored in the GitHub OIDC workflow identity and the registry digest.
  Operators must verify both, not just the tag.
- The workflow needs `packages: write`, `contents: write`, and `id-token: write` for the
  publish job; other jobs remain read-only.
- The image is currently built for `linux/amd64`. Multi-arch release builds are a follow-up
  and must update the digest/verification instructions together.
- A vulnerability exception is a release decision with an owner and expiry, not a silent
  ignore. Expired exceptions fail the scan.
- The Compose verification is a release smoke test; production remains the Helm chart on a
  supported cluster. Database migrations still require a backup and the documented rollback
  path.

## Verification

- `deploy/release-verify/verify-local.sh` — clean install, upgrade, rollback, and migration history.
- Release workflow dry-run — build, Trivy gate, SPDX SBOM, verification.
- Tag release — signed digest, signed SBOM, provenance attestation, release manifest.
- `cosign verify`, `cosign verify-attestation`, and `cosign verify-blob` instructions are in
  `docs/release-engineering/release-process.md`.
