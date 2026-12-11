# ADR 0024: Pinned and scanned assessment tool images

- Status: Accepted
- Date: 2026-12-11
- Issue: #30

## Context

Tool provenance must be reviewable. A mutable tag can change bytes between review and
execution, and an image without SBOM/vulnerability evidence cannot be approved safely.

## Decision

- `deploy/tools/catalog.json` is the single allowlist of assessment tool images.
- `ToolCatalogValidator` requires for every entry:
  - a `repository@sha256:<64 hex>` reference (mutable tags are rejected);
  - a CycloneDX SBOM with at least one component, plus a matching SHA-256;
  - a scanner report whose `summary.critical`/`summary.high` match the catalog and are
    both zero, plus a matching SHA-256;
  - a human reviewer, review timestamp, and change reference;
  - evidence paths that stay under the catalog directory.
- The `Trex.Sandbox.Runner` host exposes `tools validate --catalog <path>` and exits `1` on
  validation failure.
- CI runs that command after build, so an unapproved or unpinned image change cannot merge.
- An empty catalog is valid: no assessment tool image is approved until evidence exists.
- The update/review process is documented in `deploy/tools/README.md`. Custom exploit
  payloads and unreviewed binaries are not permitted.

## Consequences

- Adding or rotating a tool image is a reviewed, GitOps change with evidence.
- The SBOM/scan gates are critical/high = 0; an operator may choose a stricter policy in
  review but CI enforces the documented baseline.
- Runtime sandbox composition can later consume the same catalog to reject images that are
  not approved; the sandbox abstraction already requires digest pinning.

## Verification

- `ToolCatalogValidatorTests` covers empty/valid catalogs, tag rejection, missing evidence,
  hash mismatch, critical/high gate, catalog/report mismatch, missing review, path escape,
  malformed SBOM, and duplicate digests.
- `dotnet run --project src/Trex.Sandbox.Runner -- tools validate --catalog deploy/tools/catalog.json`
  passes on the committed catalog.
