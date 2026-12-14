# Assessment tool image catalog

`deploy/tools/catalog.json` is the single allowlist of assessment tool images. CI runs
`dotnet run --project src/Trex.Sandbox.Runner -- tools validate --catalog deploy/tools/catalog.json`
and blocks a change when any entry is not digest-pinned, is missing evidence, has a hash
mismatch, fails the critical/high vulnerability gate, or lacks human review.

An empty catalog is valid: it means no assessment tool image is approved yet.

## Entry contract

Each image entry must contain:

- `name` — unique, human-readable tool name.
- `reference` — `repository@sha256:<64 hex>`; a mutable tag alone is rejected.
- `purpose` — why the image is needed and what it does.
- `sbom.path` / `sbom.sha256` — CycloneDX JSON with at least one component, and the
  SHA-256 of the file.
- `scan.path` / `scan.sha256` — scanner report JSON with `scanner` and
  `summary.critical` / `summary.high` matching the catalog counts. Both counts must be 0.
- `review.approvedBy` / `review.approvedAtUtc` / `review.changeReference` — human review
  identity and the PR/change that approved this digest.

Evidence paths are relative to the catalog directory and may not escape it.

Example scan report shape:

```json
{
  "scanner": "trivy",
  "version": "0.58.0",
  "target": "example/tool@sha256:...",
  "summary": { "critical": 0, "high": 0, "medium": 2, "low": 7 },
  "findings": []
}
```

## Update and review process

1. Build or select the tool image, then pin it by the immutable repository digest.
2. Generate a CycloneDX SBOM (for example with Syft) and a vulnerability scan (for example
   with Trivy or Grype) against that exact digest.
3. Store both files under `deploy/tools/evidence/` and record their SHA-256 values.
4. Add or update the catalog entry with the reviewer and change reference.
5. Open a PR. CI validates the catalog; a human reviewer confirms the tool has no custom
   exploit payloads or unreviewed binaries.
6. Merging is the only way an image becomes approved. Do not edit running environments
   out of band.

Removing an image requires removing its entry in the same PR. Rotating a digest requires a
new entry value and regenerated evidence; editing only the tag is not permitted.

## Local validation

```sh
dotnet run --project src/Trex.Sandbox.Runner -- tools validate --catalog deploy/tools/catalog.json
```

The command exits `0` for a valid catalog, `1` for validation errors, and `2` for usage.

## Web assessment scanner

`tools/Trex.WebScanner` is the clean-room, non-destructive scanner behind the `web.*` tools.
Its image is built with `deploy/tools/Dockerfile.webscanner` and registered in the catalog
under the namespace name `web`, so `web.http_inspect`, `web.crawl_links`, and
`web.passive_checks` all resolve to the same pinned image. It performs GET/HEAD-only
inspection, bounded same-origin crawling, and passive response analysis; it never sends
state-changing requests or exploit payloads, and it requires `HTTP_PROXY`/`HTTPS_PROXY` so
target traffic cannot bypass the egress boundary.

The committed digest is the reviewed local build. Regenerate the SBOM and scan evidence and
re-pin the digest when the image is published to an approved registry.
