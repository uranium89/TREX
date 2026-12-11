# ADR 0032: Tenant isolation in application and data paths

- Status: Accepted
- Date: 2026-12-11
- Issue: #38

## Context

Multiple tenants share one deployment. Cross-tenant reads or writes are a safety-critical
failure, not just a UI bug. Isolation must cover HTTP, jobs, evidence, findings, exports,
and audit, and must fail closed when context is missing.

## Decision

- Add async-local `ITenantContext`, set from the authenticated identity or the development
  header fallback by middleware, and cleared after the request.
- `TenantGuard` fails closed when a registered context is unset and denies mismatches. Apply
  it in evidence, findings, retests, browser capture, and bundle export.
- Add EF Core global query filters for every entity with `TenantId`. The filter is inactive
  only when no tenant context exists (migrations/system tests).
- Keep explicit tenant predicates in repositories; cross-tenant guessed ids return null.
- Provide optional PostgreSQL RLS policies in `deploy/postgres/tenant-rls.sql`; enabling them
  requires setting `trex.tenant_id` per transaction and a non-BYPASSRLS application role.
- Document background job, cache, object storage, and administrative access requirements.

## Consequences

- Missing tenant context is an error for tenant-scoped application services.
- Raw SQL and administrative paths must be reviewed separately; they bypass EF filters.
- RLS is deployment-optional but fail-closed when enabled.
- Jobs must establish tenant context in their scope.

## Verification

- `TenantIsolationTests`: fail-closed guard, mismatch denial, EF filtering, guessed id
  denial, cross-tenant repository denial, and unfiltered system access for migrations.
- Existing API governance tests continue to pass through the tenant middleware.
