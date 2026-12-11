# ADR 0018: Persisted, safely searchable execution traces

- Status: Accepted
- Date: 2026-12-11
- Issue: #53

## Context

Later workers benefit from seeing what earlier runs observed. Raw transcripts can contain
credentials, personal data, prompt injection, or target payloads. They must be bounded,
redacted, scoped, retained, and presented to models as untrusted data.

## Decision

- Store traces in `execution_traces` with tenant, engagement, intent, worker, tool/source,
  outcome, timestamp, provenance, and content.
- Append redacts credentials (shared audit redactor) and email addresses, then bounds content
  to 16 KB with an explicit `[TRACE_TRUNCATED]` marker.
- Every trace has a retention expiry (`TraceOptions.Retention`, default 30 days).
  `PurgeExpiredAsync` deletes expired rows for a tenant/engagement.
- Search is tenant/engagement scoped, latest-first, bounded (default 50, max 200), and supports
  intent/worker/tool/source/text filters and a `before` cursor. List results expose bounded
  excerpts and indicate truncation. Detail reads are scoped and expired traces are not
  returned.
- Search and detail reads append `trace.searched`/`trace.accessed` audit records. Cross-tenant
  or cross-engagement ids return empty/not-found by construction.
- `FormatForModelAsync` wraps retrieved trace content in the nonce-tagged untrusted frame.
  Framing is defense in depth; model proposals still go through strict parsing and every
  governed policy/tool check.
- HTTP endpoints exist under `/api/governance/engagements/{id}/traces`; they use the existing
  caller/tenant filter.

## Consequences

- Traces can inform later work without becoming trusted instructions.
- Retention is explicit and purge is a service operation; a scheduled host can call it.
- Search is intentionally simple (ILIKE + filters) and bounded; large-scale indexing is future
  work.
- Raw target/model payloads are minimized but callers must still avoid writing secrets into
  trace content.

## Verification

- Service tests cover redaction, truncation, expiry, bounded search/audit, untrusted framing,
  and purge.
- PostgreSQL tests cover tenant scoping, pagination, expiry purge, and bounded rows.
- API tests cover redacted list/detail reads and cross-tenant denial.
