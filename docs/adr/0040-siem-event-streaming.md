# ADR 0040: Bounded SIEM event streaming

- Status: Accepted
- Date: 2026-12-11
- Issue: #45

## Context

Customers need security events in their SIEM without allowing streaming to weaken audit
retention, leak secrets, or cause unbounded retries.

## Decision

- `SiemStreamingService` reads tenant audit entries after a cutoff and maps them to
  `SiemEvent` with stable id (`tenant:sequence`), timestamp, action, outcome, actor,
  engagement, and reason.
- Support CEF and JSON; CEF escapes delimiters/newlines.
- Tenant SIEM configuration (`siem_configs`) controls enabled/format/endpoint/secret name.
  Streaming requires `ManageIntegrations`, tenant context, and matching tenant.
- Batches are bounded (500); sink failures retry at most three times with bounded delay,
  then drop the batch and audit the failure. Delivery results expose delivered/dropped/retries.
- Streaming is a copy; audit retention remains governed by #41. Reasons are already redacted
  audit text; no evidence bodies or secrets are exported.

## Consequences

- Delivery/backpressure is observable; drops are explicit and audited.
- A SIEM outage does not block the source audit write path.
- Deduplication uses the stable audit sequence id.

## Verification

- `SiemStreamingServiceTests`: tenant filtering, CEF/JSON provenance, transient retries,
  persistent drop/audit, authorization, disabled configuration.
