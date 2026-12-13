# TREX architecture baseline

TREX is split into projects so that authorization, scope, evidence, and audit rules can be
tested without a database, model provider, sandbox, or web server. Fewer dependencies make
those rules easier to review and harder to bypass accidentally.

## Projects

| Project | Responsibility | May depend on |
| --- | --- | --- |
| `src/Trex.Domain` | Entities, value objects, invariants, domain events, pure state machines. | Base class library only. |
| `src/Trex.Application` | Use cases, ports, authorization orchestration, DTO boundaries. | Domain. |
| `src/Trex.Infrastructure` | PostgreSQL/EF Core, LLM providers, telemetry exporters, external adapters. | Application, Domain. |
| `src/Trex.Api` | ASP.NET Core host and composition root. | Application, Infrastructure, Domain. |
| `frontend/` | React + TypeScript + Ant Design SPA, served by non-root Nginx. Not a .NET project; talks to the API over HTTP only. | — |
| `src/Trex.Agents` | Planner, worker, and agent orchestration implementations. | Application, Domain. |
| `src/Trex.Sandbox.Runner` | Sandbox process host behind the runner abstraction. | Application, Domain. |
| `tests/Trex.Architecture.Tests` | Dependency-direction guard for the solution. | All production projects. |

`Trex.EgressProxy` will be added when the egress boundary is implemented. It is a security
boundary and must not be bypassed by any tool or agent.

## Dependency rules

1. The domain never references application, infrastructure, hosting, provider SDKs, or
   telemetry SDKs.
2. The application layer defines ports and use cases. It never references EF Core, Npgsql,
   ASP.NET Core, OpenTelemetry, or a provider-specific model SDK.
3. Infrastructure implements application ports. Provider-specific SDKs live only there.
4. The API is the only .NET composition root. It may reference infrastructure where
   hosting requires it; business rules stay out of it. The frontend never enforces
   authorization — the API remains the sole authority (ADR 0046).
5. Agents and the sandbox runner consume application contracts. They may not reach around
   governance, audit, or egress services.

`tests/Trex.Architecture.Tests` fails when a new `Trex.*` assembly reference violates these
rules. Run it with:

```sh
dotnet test tests/Trex.Architecture.Tests
```

## Runtime composition

The API is the initial HTTP composition root. The React frontend (`frontend/`) is a
separate static bundle served by non-root Nginx (`Dockerfile.web`), which proxies
`/api/*` and `/auth/*` to the API; it holds no credentials and cannot become an
authorization boundary. The sandbox runner is a separate host for the same reason.

The API also hosts an MCP (Model Context Protocol) server at `POST /mcp` so external AI agents
can read governance state and run governed actions through the same authorization path (see
[ADR 0045](adr/0045-mcp-server-for-agents.md)). Its protocol dispatch lives in
`src/Trex.Application/Mcp` and is transport-agnostic; the HTTP boundary lives in
`src/Trex.Api/Mcp`.

## Decisions

Architecture decisions are recorded in [docs/adr](docs/adr/). Material changes to persistence,
model access, isolation, or authorization require an ADR before implementation.

Persistence details, migration commands, and the tenant-isolation caveat are documented in
[docs/database.md](../database.md). Telemetry configuration and redaction rules are in
[docs/observability.md](../observability.md). The approved v0 threat model is in
[docs/security/threat-model-v0.md](../security/threat-model-v0.md); unresolved decisions are
tracked in #62.
