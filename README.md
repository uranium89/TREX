# TREX

AI autonomous penetration testing system. Self-hosted, model-agnostic, evidence-backed findings.

TREX is defensive-assurance software for **authorized** security assessments only.
Licensed under the [MIT License](LICENSE).

Current capabilities include governed engagements with immutable, separately approved
Rules of Engagement (RoE); a default-deny scope engine and action policy; a
model-agnostic LLM gateway with token budgets; a governed MCP server and pinned tool
registry for external agents; tamper-evident, content-addressed evidence capture;
OIDC/RBAC plus local accounts with tenant isolation; PDF/Markdown/HTML reporting and
JSON/SARIF/OpenAPI exports; and a React + Ant Design v6 operator console. Assessment
actions always remain behind the same authorization, scope, approval, and audit
boundaries — see [docs/architecture.md](docs/architecture.md) and
[docs/adr/0046-decoupled-ant-design-frontend.md](docs/adr/0046-decoupled-ant-design-frontend.md).

**Quick navigation:** [User wiki — How to Use](docs/wiki/Home.md) ·
[Quickstart](docs/operations/docker-compose.md) ·
[User guide](docs/ui.md) · [Architecture](docs/architecture.md) ·
[Security](docs/security/README.md) · [Documentation index](docs/README.md)

## Repository layout

```text
src/Trex.Domain            Domain rules and invariants (no framework dependencies)
src/Trex.Application       Use cases and ports
src/Trex.Infrastructure    PostgreSQL, external adapters, telemetry exporters
src/Trex.Api               ASP.NET Core API host (HTTP/JSON + OpenAPI)
frontend/                  React + TypeScript + Ant Design SPA (served by Nginx)
src/Trex.Agents            Planner/worker orchestration
src/Trex.Sandbox.Runner    Sandbox process host
tests/                     Unit, architecture, and integration tests
docs/                      Architecture, operations, and ADRs
```

See [docs/architecture.md](docs/architecture.md) for dependency rules.

## Prerequisites

- .NET SDK 10.0.405 or a compatible .NET 10 feature band (see `global.json`).
- Node.js 22 with npm for the `frontend/` SPA.
- Docker for PostgreSQL integration tests and container builds; Chromium (one time,
  `npm --prefix frontend run test:e2e:install`) only for the local browser end-to-end suite.

## Build and test

```sh
dotnet restore Trex.sln --locked-mode
dotnet build Trex.sln --configuration Release --no-restore
dotnet test Trex.sln --configuration Release --no-build
dotnet format Trex.sln --verify-no-changes --no-restore

cd frontend
npm ci
npm run typecheck
npm run lint
npm test
npm run build
```

The frontend has its own gates (Node 22):

```sh
cd frontend
npm ci
npm run typecheck
npm run lint
npm test
npm run build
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

The React operator console (M12, see [ADR 0046](docs/adr/0046-decoupled-ant-design-frontend.md))
provides the engagement workspace at `/engagements` and `/templates` and talks to the
governance API at `/api/governance` and `/auth/*`. `Trex.Api` is the sole authority for
authorization, RoE validation, scope, approval, and tenant isolation; the browser only
holds the HTTP-only `trex_session` cookie and never stores tokens or secrets. In
production the SPA is served by a non-root Nginx container that proxies `/api/*` and
`/auth/*` to the API; for separated origins the API supports allowlist-only CORS via
`Cors:AllowedOrigins` plus a cookie CSRF origin guard (ADR 0046).

```sh
dotnet run --project src/Trex.Api
cd frontend && npm ci && npm run dev   # Vite proxies /api and /auth to localhost:5202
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

## Contributing, Security, and Support

- [CONTRIBUTING.md](CONTRIBUTING.md) — setup, verification gates, dependency rules, and
  PR expectations.
- [SECURITY.md](SECURITY.md) — private vulnerability reporting (never a public issue).
- [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) — community standards.
- [SUPPORT.md](SUPPORT.md) — where to ask usage questions vs file bugs.
- [CHANGELOG.md](CHANGELOG.md) — notable changes by release.

## Decisions

Architecture decisions are recorded in [docs/adr](docs/adr/).
