# Tenant isolation

Tenant context is established from the authenticated identity (or the development header
fallback) and stored in an async-local `ITenantContext`. It is never read from a request body
or model output. The `X-Actor-Id`/`X-Tenant-Id` headers are read only when
`Auth:AllowHeaderFallback` is enabled; MCP requests always use the tenant of the validated
agent key.

## Application layer

- `TenantGuard.Ensure` fails closed when a tenant context is registered but unset, and denies
  a mismatched tenant. Evidence, findings, retests, browser capture, and bundle export call it
  before doing work.
- `RbacAuthorizationService.EnsureTenant` denies cross-tenant authorization even when the
  caller has the capability.
- All repositories accept and filter by tenant; guessed ids from another tenant return null.

## Database layer

- EF Core global query filters are applied to every entity with a `TenantId` property. The
  filter uses the current async-local tenant; when no tenant is set (migrations, system
  tests), no filter is applied.
- `deploy/postgres/tenant-rls.sql` provides optional PostgreSQL row-level security policies.
  When enabled, application traffic must use a non-superuser role and set
  `trex.tenant_id` per transaction/connection; unset context denies all rows. Do not use a
  `BYPASSRLS` role for application traffic.
- Raw SQL/`ExecuteSqlInterpolated` bypasses EF filters; such queries must include tenant
  predicates and are reviewed.

## Background jobs and storage

- Workers must set `ITenantContext` in the scope that loads the engagement/intent before
  accessing tenant data. A missing context fails closed.
- Object storage keys include the tenant id and are never served from a cross-tenant path.
- Caches or exports keyed by tenant must not be shared across tenants.
- Audit records carry tenant ids and are queried with the tenant predicate.

## Provisioning and pooling

- The application uses a single database role with row-level policies (optional) or
  application filters; do not share a privileged administrative connection with request
  processing.
- Connection pooling is safe with async-local tenant state because filters are evaluated per
  query; if RLS is enabled, reset/clear `trex.tenant_id` when a pooled connection is returned
  or set it per transaction with `SET LOCAL`.
- Administrative access is a separate, audited path with explicit tenant selection; it must
  not silently widen an ordinary request.

## Verification

- `TenantIsolationTests` covers missing/mismatched context, EF filtering, guessed ids, and
  repository denial.
- API tests exercise tenant-context middleware through the existing governance flows.
