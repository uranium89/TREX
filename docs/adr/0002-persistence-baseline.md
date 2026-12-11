# ADR 0002: PostgreSQL and EF Core persistence baseline

- Status: Accepted
- Date: 2026-12-11
- Issue: #11

## Context

TREX needs a reproducible relational baseline before governance aggregates and evidence
records are implemented. Multiple API replicas may start at the same time, and schema
changes must be applied exactly once without manual environment changes.

## Decision

- Use EF Core with the Npgsql provider and PostgreSQL as the system of record.
- Keep `TrexDbContext` and provider configuration in `Trex.Infrastructure`; application and
  domain code do not reference EF Core.
- Store the initial migration in source control and apply migrations through code, never by
  hand in an environment.
- Serialize startup migration with a PostgreSQL session advisory lock
  (`pg_try_advisory_lock`) and fail after a configurable timeout instead of racing.
- Gate startup migration with `Database:AutoMigrate` (default `true`). Tests and tools can
  disable it.
- Use a minimal `system_settings` table as the persistence probe. Product aggregates are
  added with their own migrations in later milestones.
- Reserve a non-null `tenant_id` column and include it in the primary key so the isolation
  key is visible from the first schema. This does **not** implement tenant isolation.

## Tenant isolation

`tenant_id` is present, but there is no global query filter, tenant resolver, or cross-tenant
authorization yet. Issue #38 owns tenant isolation. Do not expose this table through an API
or treat the column as an enforced boundary before that work lands.

## Testing

`tests/Trex.Infrastructure.Tests` starts a disposable PostgreSQL container, creates an
isolated database per test, and verifies:

- the migration creates the expected schema and history entry;
- four concurrent migrators apply the migration exactly once;
- settings round-trip with tenant-scoped keys;
- duplicate keys for the same tenant are rejected by the database.

## Consequences

- The API requires `ConnectionStrings:Trex` at startup. Supply it through the environment or
  a secret store; never commit credentials.
- Every schema change is a reviewed migration file plus an integration test.
- The migration lock is per database and released when the session ends.
- Real deployments still need backups, retention, and HA topology; those are separate
  milestones and must not be simulated with manual database edits.
