# ADR 0039: Jira and ServiceNow ticket synchronization

- Status: Accepted
- Date: 2026-12-11
- Issue: #44

## Context

Teams need remediation tickets without duplicating them or leaking evidence. Connector
credentials must be tenant-scoped and least-privileged.

## Decision

- Add provider-generic `TicketSyncService` with Jira/ServiceNow connections stored per tenant
  (`ticket_connections`), including base URL, project, and the name of the secret holding the
  bearer token.
- Tokens are read through `SecretService` (envelope-encrypted, capability-gated, audited).
- Map finding identity, title/summary, severity, status, asset, and **evidence references**
  only; never raw evidence content.
- One link per `(tenant, finding, provider)` (`ticket_links`) makes replays idempotent.
- Connector failures retry at most three times with bounded delay; persistent failures are
  audited and surfaced.
- `HttpTicketConnector` posts Jira issues or ServiceNow incidents using tenant base URLs.
- Sync requires `ManageIntegrations`, matching tenant, and tenant context.

## Consequences

- Timeout/replay cannot create duplicate tickets for the same finding/provider.
- Revoking the secret prevents further syncs; existing links remain.
- Connector field mapping is documented in code and can be extended per provider.

## Verification

- `TicketSyncServiceTests`: create/idempotent replay, transient retry, persistent failure,
  missing token, authorization, missing connection, cross-tenant denial, no raw evidence.
