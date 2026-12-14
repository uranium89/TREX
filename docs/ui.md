# Governance operations UI

The operator console is a standalone React + TypeScript + Ant Design (antd v6) SPA under
`frontend/` (M12, see [ADR 0046](adr/0046-decoupled-ant-design-frontend.md)). It exposes:

- `/dashboard`, `/engagements` (Tasks), `/templates` — entry-point operator pages. Both
  entry points expose **Scan Website URL** / **Quick Website Assessment**, which stages a
  Draft engagement and Draft RoE from a URL.
- `/engagements/{id}` — lifecycle actions, approved RoE summary, action policy, approval
  queue, RoE drafting, scope check, stop controls, recent audit records, broadcast, report,
  and the operational tabs (exploration graph, asset coverage, findings, retests,
  test assets, credentials, interception approval, sessions). URL-backed engagements also
  show a 5-step **Web assessment** stepper (target/RoE, independent approval, ready,
  running with live runner status, completed).
- `/engagements/{id}/runtime` — redirects to `/engagements/{id}?tab=exploration-graph`.
- `/findings`, `/traffic`, `/chat` — analyst workspace.
- `/tool-execution`, `/llm-recording`, `/assets`, `/asset-sync`, `/workspace`, `/browser` —
  runtime operations.
- `/system/*` — administration and security consoles (accounts, agent keys, LLM, agents,
  MCP, skills, tools, notifications, interception rules, asset interception, approvals,
  logs, settings).
- `/login`, `/account/password` — account/OIDC sign-in and password change.

## Running locally

Start PostgreSQL and the API first:

```sh
export ConnectionStrings__Trex='Host=localhost;Port=5432;Database=trex;Username=trex;Password=<local-only>'
dotnet run --project src/Trex.Api
```

Then start the Vite dev server (it proxies `/api/*` and `/auth/*` to
`http://localhost:5202`, or `VITE_API_TARGET` when set, so the HttpOnly session cookie
works unchanged):

```sh
cd frontend
npm ci
npm run dev
```

Optional local-only identity headers can be injected **by the dev proxy** (never by the
browser bundle) via `VITE_DEV_ACTOR_ID` / `VITE_DEV_TENANT_ID` in the environment.

## Identity

Sign-in uses local accounts (`POST /auth/accounts/login`) and/or OIDC ID-token exchange
(`POST /auth/oidc/exchange`); both set the HTTP-only `trex_session` cookie on the API.
`GET /auth/config` (public, non-secret) reports which methods are enabled. The SPA never
stores session tokens, OIDC ID tokens, passwords, RoE contents, credentials, or captured
traffic in browser storage, URLs, or logs — the cookie set by the API is the only
credential. The only persisted browser preference is the non-sensitive `trex.theme`
light/dark choice.

In local Development the API may also use `X-Actor-Id` / `X-Tenant-Id` headers. The header
fallback is disabled by default and must be enabled explicitly in Development
(`Auth:AllowHeaderFallback=true`, see ADR 0043). This is a development identity, not
authentication. Do not expose the API or UI to an untrusted network. The server still
enforces lifecycle, RoE, policy, scope, stop, self-approval, and audit rules; the header
is not a policy bypass.

For separated origins, `Trex.Api` supports allowlist-only CORS (`Cors:AllowedOrigins`,
credentials allowed, never wildcard+credentials) and a cookie CSRF origin guard
(`SpaOriginGuardMiddleware`, ADR 0046). In the Compose/Helm deployments the SPA is served
same-origin by non-root Nginx proxying `/api/*` and `/auth/*`, so no CORS configuration
is required.

## Safety behavior in the UI

- The UI is never the authority. Every state change is revalidated by the API and domain.
- Self-approval is hidden in the UI where the requester is known and rejected by the domain
  and API regardless.
- Approved RoE records are displayed read-only. Amendments are new drafts requiring a new
  approval by another human.
- Pause, resume, complete, and abort require confirmation via `ConfirmActionModal`; the
  current state is shown and invalid actions are disabled. Stop actions carry explicit
  reasons and audit records.
- Revealed credentials and one-time reset tokens/agent keys are held only in ephemeral
  component state (auto-hidden / cleared on dismiss) and are never persisted.
- Traffic inspection defaults to the redacted view (`raw=false`); raw payloads load only
  through the explicit audited reveal and are not retained.
- The UI does not use browser storage, client-side logging, or URLs to carry RoE contents,
  credentials, evidence, or target data. Only engagement ids, a `tab` slug, and numeric
  audit limits appear in URLs.
- The quick URL scan flow requires an authorization attestation (party, validity window,
  document SHA-256, signature reference). The optional file helper computes the hash
  in-memory with Web Crypto and never uploads the document. The created task always starts
  as `Draft`; the stepper blocks self-approval and requires a second authorized reviewer.
- Loading, empty, error, and success states use `role="status"`, `role="alert"`, and
  `aria-live`; tables have captions and column headers; the layout is responsive and
  keyboard focus is visible.

## Design system (Ant Design v6)

- One root `ConfigProvider` (light/dark algorithms, semantic tokens first — no internal
  `.ant-*` overrides) wrapping antd `<App>` for `message`/`modal`/`notification` hooks.
- Shared components in `frontend/src/components/common/` — `StatusBadge`,
  `ConfirmActionModal`, `PageSkeleton` — are the standard way to render status pills,
  confirmations, and loading states. Destructive or lifecycle actions must use
  `ConfirmActionModal`; approved RoE stays read-only and self-approval remains blocked
  in the UI and the API.
- All API traffic goes through the typed client in `frontend/src/api/` with
  `credentials: 'include'`; RFC 7807 `ProblemDetails` map to a single `ApiError` type.
- Theme tokens derive from the pre-M12 host palette (`frontend/src/theme/trexTheme.ts`);
  dark mode toggles the `.dark` class and the `trex.theme` storage key (the only
  persisted preference). The pre-paint script is same-origin (`/theme-init.js`) so the
  strict CSP needs no inline-script allowance.
- All static assets are built locally (no external CDNs/fonts/scripts), preserving
  offline/air-gapped deployments and the strict CSP served by Nginx.

## Verification

`tests/Trex.Api.Tests` drives the real API host against PostgreSQL and covers the full
Draft → PendingApproval → Approved → Running → Paused → Running → Aborted flow, RoE
approval, policy configuration, self-approval rejection, stop/clear, global stop
visibility, scope denial, caller-identity rejection, template listing, and the SPA
boundary (auth config, CORS, CSRF origin guard).

The frontend suite (`frontend/src/**/__tests__/`) uses Vitest with a mocked `fetch`
behind the typed client to verify rendering and interaction contracts: credentials
handling, theme persistence resilience, auth pages, operator shell and global search,
dashboard/tasks/templates, engagement detail governance (self-approval blocking,
confirmation gates, 409 reload), engagement tabs (graph zoom/fit, credential reveal
lifecycle), analyst pages (findings verification, traffic redaction defaults, chat hint
denials), runtime operations, and system consoles (shown-once secrets, log polling).

Run the full gates with:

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
