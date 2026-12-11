# ADR 0037: HTML, Markdown, and PDF engagement reports

- Status: Accepted
- Date: 2026-12-11
- Issue: #42

## Context

Reports must be reviewable without trusting the agent: they need scope/authorization,
methodology, limitations, findings with provenance, evidence references, and retest status.
They must not leak unredacted data or allow HTML/script injection.

## Decision

- `ReportService` loads the engagement, current approved RoE, findings, and retests and builds
  one model used by all formats.
- Markdown and HTML renderers are deterministic; HTML encodes every dynamic value.
- PDF uses a minimal valid PDF 1.4 text renderer with a stand-in Helvetica font and no
  scripting/embedded files/external resources.
- Reports label Proposed findings as hypotheses and Verified findings separately; include
  original claims, evidence references, and latest retest result.
- Generation requires `ViewReports`, a matching tenant, and `TenantGuard`; only redacted
  evidence references are included.

## Consequences

- All formats share content and identifiers; HTML is safe for untrusted strings.
- PDF output is intentionally simple text; richer layout can replace `IPdfRenderer` without
  changing the service.
- Reports never include raw evidence bodies.

## Verification

- `ReportServiceTests`: verified/proposed distinction, references, retest status, HTML
  escaping, PDF validity/text, all formats, empty report, cross-tenant denial.
