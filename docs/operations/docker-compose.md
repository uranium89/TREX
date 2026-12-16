# Docker Compose deployment

This is the first-class single-host Docker Compose deployment for TREX. Docker is packaging
and orchestration, **not** authorization and not sufficient isolation by itself. Every
engagement still requires an approved Rules of Engagement, and no public or third-party target
may be tested without written authorization.

## What this stack runs

| Service | Default | Purpose |
| --- | --- | --- |
| `db` | always | PostgreSQL 17, internal only, persistent named volume |
| `api` | always | TREX governance API, bound to `127.0.0.1` |
| `web` | optional `ui` profile | React governance workspace (non-root Nginx static + `/api`/`/auth` reverse proxy), bound to `127.0.0.1` |
| `pi-bridge` | optional `pi` profile | Pi autonomous harness bridge (Node.js sidecar wrapping `pi --mode rpc --no-session --no-tools`); internal network only, no host port |

The current architecture has **no independently deployable worker or egress-proxy host**, so
this Compose stack deliberately does not start assessment workers or the Docker socket. There
is no route around the sandbox/egress controls because assessment execution is not exposed:
the deployment fails closed for assessment traffic. Do not add a Docker socket mount or a
worker container as a workaround.

## Prerequisites

- Docker Engine with Compose v2 (for example Docker 29).
- 2 vCPU / 4 GiB RAM minimum for the default stack; production sizing depends on engagements.
- An OIDC provider for multi-user production use, or an explicitly enabled local header
  fallback for a single-user evaluation on localhost.
- A signed TREX image digest from the release process, or a local build.

## First run

```sh
cp .env.example .env
# Edit .env: set TREX_DB_PASSWORD and OIDC settings. Never commit .env.
docker compose --profile ui up -d --build
docker compose ps
curl --fail http://127.0.0.1:8080/health
curl --fail http://127.0.0.1:8081/health
```

Without `--profile ui`, only PostgreSQL and the API start:

```sh
docker compose up -d --build
```

The API is the primary interface. The web UI requires either OIDC or the local fallback:

- **Production:** configure `OIDC_AUTHORITY`, `OIDC_AUDIENCE`, and `OIDC_ISSUER`. Leave
  `TREX_ALLOW_HEADER_FALLBACK=false`.
- **Local single-user evaluation only:** set `TREX_ALLOW_HEADER_FALLBACK=true` and keep both
  ports bound to `127.0.0.1`. This trusts `X-Actor-Id` / `X-Tenant-Id`; never expose it to an
  untrusted network.

## Configuration and secrets

Compose reads `.env` from the repository root. `.env` is git-ignored; `.env.example` contains
placeholders only. For production, inject `TREX_DB_PASSWORD` and OIDC/client secrets from a
secret manager or protected environment; do not bake them into images or commit them.

| Variable | Purpose |
| --- | --- |
| `TREX_DB_PASSWORD` | Required PostgreSQL password. Avoid characters that break the connection string, or override `ConnectionStrings__Trex` through your secret manager. |
| `TREX_API_PORT` / `TREX_WEB_PORT` | Localhost-published ports (`8080` / `8081`). |
| `OIDC_AUTHORITY` / `OIDC_AUDIENCE` / `OIDC_ISSUER` | OIDC validation settings. |
| `OIDC_REQUIRE_HTTPS_METADATA` | Keep `true` outside local testing. |
| `TREX_ALLOW_HEADER_FALLBACK` | Defaults to `false`; local single-user opt-in only. |
| `TREX_API_IMAGE` / `TREX_WEB_IMAGE` | Pin a signed release digest instead of a local build. |
| `TREX_*_MEM_LIMIT` / `TREX_*_CPUS` | Resource bounds for the single-host stack. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Optional operator-controlled collector. |
| `TREX_SANDBOX_MODE` | `Disabled` (default), `Docker`, or `Mcp`. `Disabled` keeps tool execution fail-closed. |
| `TREX_ASSESSMENT_RUNNER_ENABLED` | `false` by default. `true` starts the background runner that advances `Running` engagements. |

## Assessment execution (opt-in)

The default stack cannot execute assessment tools: `TREX_SANDBOX_MODE=Disabled` leaves the
tool sandbox unconfigured, which fails closed. This is intentional. Entering a URL in TREX does
**not** authorize scanning a third-party site; written authorization and independent approval of
the Rules of Engagement remain mandatory.

Enabling execution is a reviewed configuration change:

1. Populate and review `deploy/tools/catalog.json` with digest-pinned images and SBOM/scan
   evidence (see `deploy/tools/README.md`), and validate it with
   `dotnet run --project src/Trex.Sandbox.Runner -- tools validate --catalog deploy/tools/catalog.json`.
2. Set `TREX_SANDBOX_MODE=Docker`. The API composes the Docker sandbox runner, the per-engagement
   egress proxy, and the tool catalog adapter. The sandbox network is internal; all target
   traffic must pass the egress proxy and the approved RoE scope.
3. Optionally set `TREX_ASSESSMENT_RUNNER_ENABLED=true` to let the background runner advance
   `Running` engagements automatically. Operators can also trigger one cycle from the
   engagement stepper (`Run Step Now`).
4. Keep the Docker socket out of the API container. The sandbox adapter needs a Docker
   endpoint that is provisioned deliberately (for example a dedicated runner host), not a
   blanket socket mount in this Compose file.

## Pi harness (opt-in)

`docker compose --profile pi up -d` adds the `pi-bridge` sidecar. It wraps
`pi --mode rpc --no-session --no-tools` and can only act through TREX's governed `trex.*` MCP
tools; it never receives LLM provider API keys. Enable it in the API with
`TREX_PI_BRIDGE_ENABLED=true` (default `false`) and configure the same
`PI_BRIDGE_AUTH_TOKEN` on both sides. `TREX_MCP_API_KEY` is a capability-bound agent key from
`/system/agent-keys`; `PI_AGENT_DIR` is the host directory holding the authenticated Pi
session (`auth.json`). There is no published host port: the API reaches the bridge at
`http://pi-bridge:8090` on the internal `trex` network. See
[ADR 0048](../adr/0048-pi-autonomous-harness-sidecar.md) and
[llm.md](../llm.md).

## Local evaluation topology (host-run API, ADR 0047)

The default stack runs the API in a container. The [ADR 0047](../adr/0047-governed-web-assessment-runtime.md)
local evaluation topology instead runs `Trex.Api` on the host (Docker-sandbox assessment
mode needs the host Docker CLI and the host-side egress proxy) and lets the web container
proxy to it. It is committed as the optional override
[`deploy/compose/compose.hostapi.yaml`](../../deploy/compose/compose.hostapi.yaml), which
plain `docker compose up` does **not** load.

- **Use it when** you are evaluating Docker-sandbox assessment mode, which needs the host
  Docker CLI and the host-side egress proxy.
- **Do not use it** for plain development: the default containerized `api` service is
  simpler and isolated. This topology is for local evaluation only and must stay on
  `127.0.0.1`.

| Endpoint | Containerized default | Host-run topology (ADR 0047) |
| --- | --- | --- |
| API | `http://127.0.0.1:8080` | `http://127.0.0.1:8090` (host process) |
| Web UI | `http://127.0.0.1:8081` | `http://127.0.0.1:8081` |
| PostgreSQL | not published | `127.0.0.1:5433` |

Startup order, from the repository root with `TREX_DB_PASSWORD` set in `.env`:

```sh
# 1. PostgreSQL published on 127.0.0.1:5433 for the host API.
docker compose -f compose.yaml -f deploy/compose/compose.hostapi.yaml up -d db

# 2. Trex.Api on the host, bound to 127.0.0.1:8090 (loops until Ctrl-C).
deploy/tools/run-host-api.sh

# 3. Web container proxying to the host API. --no-deps skips the containerized
#    api service, which this topology does not use.
docker compose -f compose.yaml -f deploy/compose/compose.hostapi.yaml up -d --no-deps web
```

Omitting `--no-deps` also starts the containerized `api` service; that is harmless but
unnecessary here. The override maps `host.docker.internal` to the Docker host gateway.
Docker Desktop routes that name to the host loopback, where the API listens; on Docker
Engine for Linux it resolves to the bridge gateway, which cannot reach a loopback-only API.
Use Docker Desktop for this topology (or a bridge-reachable forwarder) and never widen the
API bind beyond `127.0.0.1`.

The web healthcheck probes the API upstream, so with the host API stopped
`docker compose ps` reports `web` as **unhealthy** instead of serving 502s at sign-in.

## Network exposure

- PostgreSQL has no host port mapping by default.
- The API and web UI bind to `127.0.0.1` by default.
- The ADR 0047 host-run topology additionally publishes PostgreSQL on `127.0.0.1:5433`
  and the host API on `127.0.0.1:8090`; both are loopback-only and for local evaluation.
- Do not publish the database or internal worker/proxy ports.
- Remote exposure is an explicit opt-in: put a TLS-terminating reverse proxy in front of the
  localhost ports, keep OIDC enabled, and review the firewall/network policy. The Compose
  bridge network is not a security boundary.

## Persistence

Named volumes:

- `trex-db-data` — PostgreSQL data. All current application state (engagements, audit,
  evidence blobs, findings, sessions, budgets) persists here.
- `trex-app-data` — file-backed application data mounted at `/var/lib/trex`: archive
  storage (`/var/lib/trex/archives`) and the ASP.NET Data Protection key ring
  (`/var/lib/trex/dataprotection`). Losing this volume makes stored credentials and LLM
  API keys unreadable, because they are encrypted with the key ring.

`docker compose down` preserves volumes. `docker compose down -v` deletes them; use it only
for a deliberate clean reset.

## Health, logs, and troubleshooting

```sh
docker compose ps
docker compose logs -f api
docker compose logs -f web
docker compose logs -f db
```

| Symptom | Check |
| --- | --- |
| API 401/403 | OIDC settings are correct, or the local fallback is explicitly enabled and the client sends the expected identity headers. |
| API unhealthy | `docker compose logs api`; confirm `TREX_DB_PASSWORD` matches and the database is healthy. |
| Web unhealthy / 502 at login | The API upstream is unreachable. In the host-run topology, start `deploy/tools/run-host-api.sh` (port `8090`) or unset the host-API override / a local `docker-compose.override.yml`; in the default topology check `docker compose logs api`. `curl http://127.0.0.1:8081/health` still returns 200 when only nginx is up. |
| Web 401 from API | The UI forwards the identity it has. Local accounts (`Auth__LocalAccountsEnabled`, default `true`) work without OIDC or the header fallback; configure OIDC for single sign-on, or enable the localhost-only header fallback only for development. |
| Port already in use | Change `TREX_API_PORT` / `TREX_WEB_PORT` in `.env`. |
| Migration failure | Back up first, inspect logs, and see the upgrade/rollback section. Never run concurrent migrations. |
| Permission error on `/var/lib/trex` | Recreate the named volume and confirm the image user is `65534:65534`. |
| Stored credentials or LLM keys unreadable after restart | The Data Protection key ring was ephemeral. Ensure `DataProtection__KeysDirectory` points at the persistent volume (`/var/lib/trex/dataprotection` in Compose); the API logs a startup warning when it is unset outside Development. |
| Stored credentials or LLM keys unreadable after restart | The Data Protection key ring was ephemeral. Ensure `DataProtection__KeysDirectory` points at the persistent volume (`/var/lib/trex/dataprotection` in Compose); the API logs a startup warning when it is unset outside Development. |

## Upgrade

1. Back up the database (below) and the encrypted evidence/archive data.
2. Pin the new signed image digest in `.env` or pull the release image.
3. Apply the new stack:

```sh
docker compose pull
docker compose --profile ui up -d --no-build
docker compose ps
curl --fail http://127.0.0.1:8080/health
```

4. Review the release notes for migration warnings. Startup runs the advisory-locked
   migration path.

## Rollback

- If the schema is backward compatible, set the previous image digest/tag and recreate:

```sh
docker compose --profile ui up -d --no-build
```

- If the migration is not backward compatible, stop the API/web, restore the database backup
  from before the upgrade, then start the previous image.
- Never run two migrators concurrently.

## Backup and restore

```sh
# Backup
docker compose exec -T db pg_dump -U trex -d trex -Fc > "trex-$(date -u +%Y%m%dT%H%M%SZ).dump"

# Restore into a stopped application stack
docker compose stop api web
docker compose exec -T db dropdb -U trex --if-exists trex
docker compose exec -T db createdb -U trex trex
docker compose exec -T db pg_restore -U trex -d trex --clean --if-exists < backup.dump
docker compose start api web
```

Also back up any file-backed archive/evidence object storage and retain the KMS wrapping keys
for the same window. See [HA, backup, and restore](ha-and-backup.md).

## Verification and CI

```sh
docker compose --profile ui config --quiet
./deploy/docker/smoke.sh
```

The smoke script builds the stack, waits for readiness, creates synthetic governance data,
restarts the stack while preserving volumes, verifies the data persisted, and removes the
stack. It uses only local fixtures and never contacts a model or target. CI runs `docker
compose config` and the same smoke test.

## Limitations

- Single-host only; no HA, planner leadership, or multi-replica API.
- Assessment execution is opt-in (`TREX_SANDBOX_MODE`, `TREX_ASSESSMENT_RUNNER_ENABLED`) and
  fail-closed by default; this deployment does not bundle an independently deployable
  worker/egress-proxy host.
- The optional web UI is a development-identity client; production UI access requires OIDC.
- Docker Compose is not a substitute for an approved Rules of Engagement or target
  authorization.
- Signed image verification is documented in
  [the release process](../release-engineering/release-process.md).

## Decision record

See [ADR 0044](../adr/0044-docker-compose-deployment.md).

## Account login

Local account login, bootstrap, lockout, and reset procedures are documented in
[account-login.md](account-login.md). Set `TREX_LOCAL_ACCOUNTS_ENABLED=false` when OIDC is the
only approved sign-in path.
