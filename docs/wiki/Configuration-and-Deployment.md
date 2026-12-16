# Configuration & Deployment

This page is the operator configuration reference for TREX. Every key below maps to a
real setting in `compose.yaml`, `src/Trex.Api/appsettings.json`, `.env.example`, or the
Helm chart. Secrets belong in environment variables or a secret store — never in source,
git, or command-line arguments.

## Deployment shapes at a glance

| Shape | When to use it | Entry point |
| --- | --- | --- |
| Docker Compose (single host) | Evaluation and small single-host installs. Runs `db` + `api` + optional `web` (Nginx SPA) under the `--profile ui` profile. No worker/egress container — assessment execution fails closed. | [`compose.yaml`](../../compose.yaml), [docker-compose.md](../operations/docker-compose.md) |
| Kubernetes Helm | Multi-replica API behind an ingress, with the optional web deployment serving the SPA. | [`deploy/helm/trex/values.yaml`](../../deploy/helm/trex/values.yaml), [ha-and-backup.md](../operations/ha-and-backup.md) |
| Local source development | Contributing and debugging. API on `:5202`, Vite dev server proxying to it. | [Getting Started](Getting-Started.md) |

In every shape, `Trex.Api` holds all authorization decisions; the web tier only serves
static assets and proxies `/api/*` + `/auth/*` to the API using `TREX_API_UPSTREAM`
(default `http://api:8080` in Compose; the Helm chart derives the in-cluster API
service URL automatically).

## Configuration reference

Environment variables use the ASP.NET Core `Section__Key` convention (double underscore
separates levels). "Sensitivity" marks values that must be treated as secrets.

### Database

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `ConnectionStrings__Trex` | — (required) | PostgreSQL connection string (`Host=db;Port=5432;Database=…;Username=…;Password=…`). | **Secret** |
| `Database__AutoMigrate` | `true` in Compose/Helm | Apply EF Core migrations at startup (once, under a PostgreSQL advisory lock). | — |
| `TREX_DB_PASSWORD` (Compose) | — (required) | Password for the Compose PostgreSQL container; also interpolated into the API connection string. | **Secret** |
| `deploy/postgres/tenant-rls.sql` | optional | PostgreSQL row-level-security policies complementing EF tenant filters. Never connect the app with a `BYPASSRLS`/superuser role in production. | — |

### Identity, sessions, and CORS

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `Auth__LocalAccountsEnabled` | `true` (Compose `TREX_LOCAL_ACCOUNTS_ENABLED`) | Enables email/password sign-in (`POST /auth/accounts/login`). Disable when OIDC is the only sign-in path. | — |
| `Auth__AllowHeaderFallback` | `false` | Development-only `X-Actor-Id`/`X-Tenant-Id` header identity. **Never enable on an exposed deployment.** | — |
| `Oidc__Authority` | empty | OIDC issuer discovery URL. Setting it enables OIDC token exchange; `/auth/config` reports it to the SPA. | — |
| `Oidc__Audience` | `trex-api` | Expected audience for OIDC ID tokens. | — |
| `Oidc__Issuer` | empty | Optional explicit issuer override. | — |
| `Oidc__RequireHttpsMetadata` | `true` | Require HTTPS for OIDC discovery metadata. | — |
| `Cors__AllowedOrigins` | empty (no CORS headers) | Allowlist-only CORS for separated SPA origins. Env form: `Cors__AllowedOrigins__0=https://app.example.com` (repeat per origin) or a comma-separated single value. Origins get credentialed CORS; never combine with a wildcard. Same-origin (reverse-proxy) deployments need no value. | — |
| `ForwardedHeaders__KnownProxies` / `__KnownNetworks` | loopback only | Explicit proxy IPs or CIDR ranges whose `X-Forwarded-For/Proto/Host` headers are trusted (Compose trusts its bridge ranges). Never trust a range that a direct client can reach. | — |
| `Auth__EnforceOriginOnCookieMutations` | `true` outside Development/Testing | CSRF origin guard for cookie-authenticated mutations. Foreign `Origin`/`Referer` values are rejected with `403`. | — |
| `Auth__Session__Lifetime` | `08:00:00` | Absolute session lifetime (maximum 24 hours). | — |
| `Auth__Session__IdleTimeout` | `00:30:00` | A session with no activity for this long stops being valid. | — |
| `Auth__Session__TouchInterval` | `00:01:00` | Minimum interval between last-seen writes for an active session. | — |
| `Auth__Session__CookieName` | `trex_session` | Session cookie name. | — |

### Encryption, archives, and evidence

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `Security__WrappingKeyBase64` | empty (archives disabled) | Base64 32-byte KEK for envelope encryption. Generate with `openssl rand -base64 32`. | **Secret** |
| `Security__WrappingKeyId` | `local-v1` | Key identifier recorded with wrapped keys. | — |
| `Evidence__EncryptionKeyBase64` | empty (archives disabled) | Base64 32-byte evidence encryption key. Generate with `openssl rand -base64 32`. | **Secret** |
| `Evidence__EncryptionKeyId` | `evidence-v1` | Evidence key identifier. | — |
| `Archive__RootDirectory` | `/var/lib/trex/archives` (Compose) | Local archive storage root. Archive endpoints fail closed (`503`) until both keys above are set. | — |
| `DataProtection__KeysDirectory` | `/var/lib/trex/dataprotection` (Compose) | Directory for the ASP.NET Data Protection key ring. Without a durable directory, stored credentials and LLM API keys become unreadable after a restart; the API logs a warning outside Development. | — |

Both encryption keys are required together: set only one and archiving stays disabled
(fail closed) rather than degrading silently.

### LLM gateway

Profiles can be managed at runtime from `/system/llm`, and the static `Llm` section
remains available for file/env-based bootstrapping. Provider entries and profiles bind
by name, e.g. `Llm__Providers__openai__ApiKey`.

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `Llm__DefaultProfile` | `default` | Profile used when an engagement does not select one. | — |
| `Llm__Providers__<name>__Type` | — | Provider adapter: `openai`, `azure-openai`, `openai-compatible`, `ollama`, `anthropic`. | — |
| `Llm__Providers__<name>__BaseAddress` | provider default | API base address override. | — |
| `Llm__Providers__<name>__ApiKey` | — | Provider credential. Prefer a secret store; never commit. | **Secret** |
| `Llm__Providers__<name>__Model` / `__Deployment` / `__ApiVersion` | — | Model/deployment selection (Azure uses Deployment + ApiVersion). | — |
| `Llm__Profiles__<name>__ProviderOrder` | — | Ordered provider chain with deterministic per-intent rotation and failover. | — |

See [llm.md](../llm.md) for the full configuration shape and behavior.

### MCP server

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `Mcp__Enabled` | `true` (Compose `TREX_MCP_ENABLED`) | Set `false` to remove the `POST /mcp` endpoint entirely. | — |
| `Mcp__MaxRequestBytes` | `1048576` (Compose `TREX_MCP_MAX_REQUEST_BYTES`) | Maximum MCP request body size. | — |

Agent credentials themselves are tenant-scoped API keys managed under
`/system/agent-keys`, not environment configuration. See
[MCP Agent Integration](MCP-Agent-Integration.md).

### Assessment runtime and Pi bridge

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `Sandbox__Mode` | `Disabled` (Compose `TREX_SANDBOX_MODE`) | Sandbox used for assessment actions. Docker mode also needs the validated `deploy/tools` catalog and a reachable egress proxy. | — |
| `AssessmentRunner__Enabled` | `false` (Compose `TREX_ASSESSMENT_RUNNER_ENABLED`) | Enables the assessment runner; execution stays behind governance, scope, and approval checks. | — |
| `PiBridge__Enabled` | `false` (Compose `TREX_PI_BRIDGE_ENABLED`) | Enables the Pi autonomous-harness bridge; the `pi-bridge` service itself only starts with the `pi` Compose profile. | — |
| `PiBridge__BaseUrl` | `http://pi-bridge:8090` (Compose `TREX_PI_BRIDGE_BASE_URL`) | Address of the pi-bridge sidecar. | — |
| `PiBridge__AuthToken` | empty (Compose `PI_BRIDGE_AUTH_TOKEN`) | Shared bearer token between the API and pi-bridge. | **Secret** |

### Traffic recording and shared browser

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `Traffic__RecordingEnabled` | deployment default | Enables the traffic recorder backing `/traffic`. | — |
| `Traffic__ProxyPort` | deployment default | Listen port for the recording proxy. | — |
| `Trex__SharedBrowser__Enabled` | `false` | Opt-in operator-controlled shared browser. Session/takeover endpoints fail closed (`503`) while disabled. | — |
| `Workspace__RootDirectory` | empty | Root directory confined workspace browsing (`/workspace`) is limited to. | — |

### Observability

| Variable / key | Default | Purpose | Sensitivity |
| --- | --- | --- | --- |
| `Observability__ServiceName` | `trex-api` | Service name in traces/metrics. | — |
| `Observability__UseConsoleLogging` | `true` | Console log exporter. | — |
| `Observability__UseConsoleExporters` | `false` | Console trace/metric exporters (local debugging). | — |
| `Observability__OtlpEndpoint` / `OTEL_EXPORTER_OTLP_ENDPOINT` | empty | OTLP collector endpoint; empty keeps telemetry local/console-only. | — |
| `Logging__LogLevel__*` | `Information` | Standard `Microsoft.Extensions.Logging` levels. | — |

### Compose-only variables

See [`.env.example`](../../.env.example) for the authoritative list: `TREX_DB_PASSWORD`
(required secret), `TREX_API_PORT`/`TREX_WEB_PORT` (both bind `127.0.0.1`),
`TREX_API_IMAGE`/`TREX_WEB_IMAGE` (signed release digests in production),
`TREX_DB_*`/`TREX_API_*`/`TREX_WEB_*` resource overrides, `TREX_ALLOW_HEADER_FALLBACK`,
`TREX_LOCAL_ACCOUNTS_ENABLED`, `TREX_MCP_*`, and the wrapping/evidence keys above.
Separately, the web container accepts `TREX_API_UPSTREAM`
(default `http://api:8080`).

## Kubernetes / Helm

The chart in [`deploy/helm/trex/`](../../deploy/helm/trex/values.yaml) deploys the API
(2 replicas, HPA, PDB by default) and, with `web.enabled=true`, the Nginx SPA
deployment/service. Highlights:

- Secrets are **never** values: set `existingSecret` to a pre-created Secret containing
  `ConnectionStrings__Trex`, OIDC client secrets, and encryption keys.
- With `web.enabled=true` and ingress enabled, `/api` and `/auth` route to the API
  service and everything else to the web service; the web deployment's
  `TREX_API_UPSTREAM` defaults to the in-cluster API service (override with
  `web.apiUpstream`).
- Validate rendering before applying:

```sh
./deploy/helm/trex/verify.sh
./deploy/kubernetes/verify-kind.sh   # local kind-based validation when available
```

See [ha-and-backup.md](../operations/ha-and-backup.md) for HA, backup, and restore
guidance.

## Troubleshooting & FAQ

**Compose fails immediately: `TREX_DB_PASSWORD is missing a value`.**
Copy `.env.example` to `.env` and set a real `TREX_DB_PASSWORD` (it is required, by
design, so stacks never start with a default password).

**API healthy but `/login` rejects every password.**
Local accounts may be disabled (`Auth__LocalAccountsEnabled=false`) — then only OIDC
works. With local accounts enabled, five failures lock the account for 15 minutes;
unlock from `/system/accounts` or `Trex.Admin unlock`.

**Archive/export endpoints return `503`.**
Both `Security__WrappingKeyBase64` and `Evidence__EncryptionKeyBase64` must be set
(`openssl rand -base64 32` each) and the API restarted. This fail-closed default is
intentional.

**`/mcp` returns 404.**
The MCP server is disabled (`Mcp__Enabled=false`/`TREX_MCP_ENABLED=false`) or the
deployment predates it. Re-enable deliberately — see
[MCP Agent Integration](MCP-Agent-Integration.md).

**Browser shows CORS/CSRF rejections in a split-origin setup.**
Same-origin deployments need no CORS values. For separated origins, list the exact
SPA origin in `Cors__AllowedOrigins` (scheme+host+port) and make sure requests carry
that `Origin`; cookie mutations from unlisted origins are rejected with `403` by the
CSRF origin guard (ADR 0046).

**Signing in works locally but not behind TLS termination.**
OIDC discovery must be reachable over HTTPS from the API
(`Oidc__RequireHttpsMetadata=true`), and the session cookie is `Secure` outside
Development/Testing — serve the stack over HTTPS or through a same-origin TLS proxy.

**Migrations seem stuck or racing on scale-out.**
`Database__AutoMigrate` runs migrations once under a PostgreSQL advisory lock at
startup. With multiple replicas, later starters wait for the lock; check that only
intended replicas run with auto-migrate enabled.

**Where is everything logged?**
Console logs by default, OTLP when configured, and the in-product ring buffer at
`/system/logs`. Logs are redacted; never log prompts, provider bodies, cookies, or
target payloads — see [observability.md](../observability.md).
