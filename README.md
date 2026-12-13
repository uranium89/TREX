# TREX

AI autonomous penetration testing system. Self-hosted, model-agnostic, evidence-backed findings.

TREX is defensive-assurance software for **authorized** security assessments only. This
repository is at the foundation milestone: it establishes build, test, persistence, and
observability baselines. It does not contain assessment behavior, exploit payloads, or
real-target tooling.

## Repository layout

```text
src/Trex.Domain            Domain rules and invariants (no framework dependencies)
src/Trex.Application       Use cases and ports
src/Trex.Infrastructure    PostgreSQL, external adapters, telemetry exporters
src/Trex.Api               ASP.NET Core API host
src/Trex.Web               Blazor web host
src/Trex.Agents            Planner/worker orchestration
src/Trex.Sandbox.Runner    Sandbox process host
tests/                     Unit, architecture, and integration tests
docs/                      Architecture, operations, and ADRs
```

See [docs/architecture.md](docs/architecture.md) for dependency rules.

## Prerequisites

- .NET SDK 10.0.405 or a compatible .NET 10 feature band (see `global.json`).
- Docker for PostgreSQL integration tests and, later, container builds.

## Build and test

```sh
dotnet restore
dotnet build --configuration Release
dotnet test --configuration Release
dotnet format --verify-no-changes
```

CI runs the same commands plus CodeQL, dependency review, CycloneDX SBOM generation, and a
blocking container scan. Signed release builds, provenance, SBOM verification, and
upgrade/rollback steps are in [docs/release-engineering/release-process.md](docs/release-engineering/release-process.md).
See [docs/ci.md](docs/ci.md) for required checks and local equivalents.

## Docker Compose quick start

A first-class single-host deployment is available for operators who do not want to assemble
services manually:

```sh
cp .env.example .env
# Set TREX_DB_PASSWORD and OIDC settings in .env; never commit .env.
docker compose --profile ui up -d --build
curl --fail http://127.0.0.1:8080/health
```

The API and web ports bind to localhost by default, PostgreSQL is not published, and the
header identity fallback is disabled. See
[docs/operations/docker-compose.md](docs/operations/docker-compose.md) for prerequisites,
secrets, OIDC, persistence, upgrades, rollback, backup/restore, troubleshooting, and the
fail-closed assessment-execution limitation.

## Run the API

The API requires a PostgreSQL connection string (see [docs/database.md](docs/database.md)):

```sh
export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=<local-only>'
dotnet run --project src/Trex.Api
curl http://localhost:5202/health
```

Startup applies pending migrations once through a PostgreSQL advisory lock. See
[docs/database.md](docs/database.md) for local setup and migration commands.

TREX uses OpenTelemetry for traces and metrics and a structured JSON log pipeline
with redaction enabled by default. Tests verify that secrets and target-derived data are not
emitted. See [docs/observability.md](docs/observability.md).

## Governance workspace

The Blazor host provides the M1 engagement workspace at `/engagements` and `/templates`.
It talks to the governance API at `/api/governance`.

```sh
dotnet run --project src/Trex.Api
dotnet run --project src/Trex.Web
```

The local UI/API can use an explicitly enabled development `X-Actor-Id` header instead of
authentication. The fallback is disabled by default; production uses OIDC/RBAC sessions. Do
not expose the development fallback to an untrusted network. See
[docs/ui.md](docs/ui.md) and [docs/adr/0010-governance-operations-ui.md](docs/adr/0010-governance-operations-ui.md).

## MCP for AI agents

The API exposes an MCP (Model Context Protocol) server at `POST /mcp` so external AI agents can
read governance state and run governed actions through the same authorization, scope, approval,
and audit boundaries as humans. Agents authenticate with tenant-scoped, capability-bound machine
API keys. See [docs/operations/mcp-server.md](docs/operations/mcp-server.md) and
[docs/adr/0045-mcp-server-for-agents.md](docs/adr/0045-mcp-server-for-agents.md).

## Safety invariants

The non-negotiable product safety invariants are documented in
[.github/copilot-instructions.md](.github/copilot-instructions.md). Do not add assessment
behavior that bypasses governance, scope, approval, audit, or egress controls.

The approved v0 platform threat model is in
[docs/security/threat-model-v0.md](docs/security/threat-model-v0.md). It records provisional
risks and mitigation gates; it does not claim the mitigations are implemented. Unresolved
decisions are tracked in #62.

## Decisions

Architecture decisions are recorded in [docs/adr](docs/adr/).
