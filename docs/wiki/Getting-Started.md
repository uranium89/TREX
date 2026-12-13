# Getting Started

Two ways to run TREX: the recommended Docker Compose stack for evaluation and
single-host operation, or local source development. Both end in the same place: a
sign-in page backed by `Trex.Api`, with the first administrator created from the CLI.

> **Authorized use only.** Run TREX only against targets you have explicit written
> authorization to assess. The header-fallback options below are for **localhost-only
> evaluation** and must never be enabled on a network-exposed deployment.

## Option A — Docker Compose (recommended)

Prerequisites: Docker Engine with Compose v2.

```sh
cp .env.example .env
# Edit .env: set TREX_DB_PASSWORD to a long random value (never commit .env).
docker compose --profile ui up -d --build
docker compose ps
curl --fail http://127.0.0.1:8080/health   # API
curl --fail http://127.0.0.1:8081/health   # Web UI (Nginx)
```

What starts:

| Service | Profile | Purpose |
| --- | --- | --- |
| `db` | always | PostgreSQL 17, internal only (not published to the host) |
| `api` | always | `Trex.Api` on `127.0.0.1:${TREX_API_PORT:-8080}` |
| `web` | `--profile ui` | React console (non-root Nginx) on `127.0.0.1:${TREX_WEB_PORT:-8081}`, proxying `/api/*` and `/auth/*` to the API |

Notes:

- There is **no worker or egress-proxy container** in Compose: assessment execution
  fails closed in this deployment. Do not mount the Docker socket as a workaround.
  See [Configuration & Deployment](Configuration-and-Deployment.md) and
  [`compose.yaml`](../../compose.yaml).
- Optional archive/evidence encryption keys (`TREX_WRAPPING_KEY_BASE64`,
  `TREX_EVIDENCE_KEY_BASE64`, generated with `openssl rand -base64 32`) must both be
  set or archive endpoints return `503`. See the configuration reference.
- Verify a deployment with `./deploy/docker/smoke.sh` (starts the stack, checks the
  web UI, the proxied `/auth/config`, and persistence across a restart).

## Option B — Local source development

Prerequisites: .NET 10 SDK, Node.js 22, and a local PostgreSQL.

```sh
# PostgreSQL for development (local-only password, never reuse in production)
docker run -d --name trex-pg -e POSTGRES_PASSWORD='<local-only>' \
  -p 127.0.0.1:5432:5432 postgres:17-alpine

export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=<local-only>'

# Terminal 1 — API (applies migrations at startup)
dotnet run --project src/Trex.Api
curl --fail http://localhost:5202/health

# Terminal 2 — Web console (Vite proxies /api and /auth to the API)
cd frontend
npm ci
npm run dev
```

Open the Vite URL (usually `http://localhost:5173`) and sign in.

## First-time bootstrap: create the first administrator

Local accounts are created with the `Trex.Admin` CLI. The password is **always read
from stdin, never from an argument**, so it never appears in shell history or the
process list:

```sh
export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=<local-only>'
printf '%s\n' "$TREX_ADMIN_PASSWORD" | \
  dotnet run --project tools/Trex.Admin -- \
  create-admin --tenant default --email admin@example.com --display-name "Initial Admin" --migrate
```

- Use `--migrate` only when the schema has not been applied yet.
- For the Compose stack, run the same CLI against the Compose database network
  instead (e.g. via `docker compose exec api …` environment), or point
  `ConnectionStrings__Trex` at the published API configuration you use locally —
  the database is intentionally not published from Compose.
- Password policy: at least 12 characters and three of four character classes;
  passwords are stored only as salted PBKDF2 hashes.
- Five failed sign-ins lock the account for 15 minutes. Unlock from
  `/system/accounts` or `Trex.Admin unlock` (see
  [System Administration](System-Administration.md)).

## Signing in

Open `/login`:

- **Email/password** — signs in with a local account (`POST /auth/accounts/login`).
- **OIDC token** — paste an ID token from your identity provider
  (`POST /auth/oidc/exchange`) when OIDC is configured.

On success the API sets the **HttpOnly `trex_session` cookie** — that cookie is the
only credential the browser holds. Nothing (passwords, tokens, RoE contents) is stored
in `localStorage`, URLs, or logs. The SPA checks `GET /auth/config` to decide which
sign-in methods to offer.

## Local-only header evaluation (warnings)

For a single-user localhost evaluation you may enable the development header fallback
so the API trusts `X-Actor-Id` / `X-Tenant-Id` headers:

- Compose: set `TREX_ALLOW_HEADER_FALLBACK=true` in `.env` (the smoke test does this
  on a throwaway stack bound to `127.0.0.1`).
- Local dev: the API's Development profile enables it, and the Vite proxy can inject
  the headers when `VITE_DEV_ACTOR_ID` / `VITE_DEV_TENANT_ID` are set.

`Auth:AllowHeaderFallback` is **disabled by default** because any caller can assert an
actor identity. Never enable it on an exposed deployment: production sign-in is
OIDC and/or local accounts over the session cookie, ideally behind TLS.

## Next steps

- Configure the deployment properly: [Configuration & Deployment](Configuration-and-Deployment.md)
- Run your first governed assessment: [Engagement Lifecycle & RoE](Engagement-Lifecycle-and-RoE.md)
- Day-to-day analyst work: [Analyst Workflow Guide](Analyst-Workflow-Guide.md)
