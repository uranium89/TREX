# Database development

TREX uses PostgreSQL with EF Core. Migrations are the only supported way to change the
schema.

## Local PostgreSQL

Run a disposable local instance (the password is local-only and must not be reused):

```sh
docker run --rm --name trex-postgres \
  -e POSTGRES_DB=trex \
  -e POSTGRES_USER=trex \
  -e POSTGRES_PASSWORD=trex-local-only \
  -p 5432:5432 \
  postgres:17-alpine
```

Configure the API without committing the value:

```sh
export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=trex-local-only'
dotnet run --project src/Trex.Api
```

Startup applies pending migrations behind a PostgreSQL advisory lock when
`Database:AutoMigrate` is `true` (the default). Disable it for read-only hosts:

```sh
export Database__AutoMigrate=false
```

## Migrations

The EF tool is pinned in `dotnet-tools.json`:

```sh
dotnet tool restore
dotnet ef migrations add <Name> \
  --project src/Trex.Infrastructure \
  --startup-project src/Trex.Infrastructure \
  --output-dir Persistence/Migrations
dotnet ef database update \
  --project src/Trex.Infrastructure \
  --startup-project src/Trex.Infrastructure
```

`TrexDbContextDesignTimeFactory` supplies a non-connecting design-time connection string so
migration scaffolding works without a database. Override `ConnectionStrings__Trex` when a
design-time command needs a live database.

## Tests

Integration tests start their own PostgreSQL container through Testcontainers:

```sh
dotnet test tests/Trex.Infrastructure.Tests
```

CI has Docker available. Tests never point at a shared or production database.

## Tenant isolation

Tenant isolation is implemented (see [docs/security/tenant-isolation.md](security/tenant-isolation.md)
for the full design):

- The authenticated identity establishes an async-local `ITenantContext`; it is never read
  from a request body or model output, and `TenantGuard` fails closed when the context is
  missing or mismatched.
- EF Core global query filters apply to every entity with a `TenantId` property **when a
  tenant context is set**. Migrations, design-time commands, and system jobs that run
  without a tenant context are unfiltered by design — run them only as deliberate
  administrative paths, never per-request.
- Optional PostgreSQL row-level security policies live in
  `deploy/postgres/tenant-rls.sql`. When RLS is enabled, application traffic must use a
  non-superuser role that sets `trex.tenant_id` per transaction/connection; an unset
  context denies all rows.
- **Never use a `BYPASSRLS` (or superuser) role for application traffic in production** —
  it silently disables the database layer of tenant isolation and leaves only the
  application filters between tenants.
