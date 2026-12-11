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

## Tenant isolation warning

The baseline schema reserves `tenant_id`, but tenant enforcement is not implemented. Do not
build or expose multi-tenant features on this table before issue #38 is complete.
