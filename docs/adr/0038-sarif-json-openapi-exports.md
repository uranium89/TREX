# ADR 0038: Versioned JSON and SARIF exports with OpenAPI

- Status: Accepted
- Date: 2026-12-11
- Issue: #43

## Context

Findings must be consumable by CI, vulnerability management, and other tools without losing
status/provenance. Machine exports must not turn a proposed hypothesis into a verified result
and must remain tenant/capability protected.

## Decision

- Add `FindingExportService`:
  - versioned JSON (`schemaVersion: 1.0`) with id, status, explicit `verified` boolean,
    severity vector/score, CWE, asset, source, evidence references;
  - SARIF 2.1.0 with rules for CWE, locations, levels, and properties including status,
    verified, original claim, evidence references;
  - proposed findings use SARIF level `note` and `verified=false`.
- Expose `/api/export/findings/{engagementId}?format=json|sarif`, protected by the session and
  `ExportEvidence` capability.
- Publish OpenAPI 3.0.3 at `/openapi/v1.json` for the export endpoint.
- Keep the JSON schema versioned; breaking changes require a new version.

## Consequences

- Consumers can validate SARIF/OpenAPI and distinguish verified findings from hypotheses.
- Exports never include raw evidence bodies or cross-tenant data.
- Contract changes are visible in the checked-in OpenAPI document and tests.

## Verification

- `FindingExportServiceTests`: JSON status/verified/evidence references, SARIF 2.1.0 levels,
  cross-tenant denial, OpenAPI parse/path.
- API tests: admin export/openapi 200, anonymous 401, operator 403.
