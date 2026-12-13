# ADR 0046: Decoupled Ant Design frontend (standalone SPA)

- Status: Accepted
- Date: 2026-12-13
- Issue: #221 (epic #220, milestone M12)

## Context

The operator console is currently rendered by Blazor Server in `src/Trex.Web`, which also
acts as a browser-facing proxy: it accepts form posts at `/login/account`,
`/login/exchange`, `/account/password/change`, and `/logout`, calls `Trex.Api` server-side,
and sets the HTTP-only `trex_session` cookie itself. That coupling means the presentation
layer cannot evolve independently of the API host, and every UI change requires rebuilding
the .NET web host.

## Decision

- Move the presentation layer to a standalone React + TypeScript + Ant Design (`antd` v6)
  single-page application under `frontend/`, built with Vite and served as static assets
  (see #222 onwards). `src/Trex.Web` is decommissioned at the end of M12 (#231).
- `src/Trex.Api` remains the sole authority for authentication, authorization, Rules of
  Engagement (RoE) validation, scope, approval, and tenant isolation. No policy logic moves
  into the browser; the SPA calls the same HTTP/JSON endpoints (`/api/*`, `/auth/*`) with
  `credentials: 'include'` and never stores tokens, passwords, RoE contents, or captured
  traffic in browser storage, URLs, or logs.
- In production the SPA is served behind a reverse proxy (Compose/Helm ingress) that routes
  `/api/*` and `/auth/*` to `Trex.Api`, so the session cookie is same-site. For separated
  origins (local Vite development, split deployments) `Trex.Api` supports opt-in,
  allowlist-only CORS driven by `Cors:AllowedOrigins`: exact scheme+host+port origins with
  credentials, never `AllowAnyOrigin` combined with `AllowCredentials`. When the setting is
  empty, no CORS headers are emitted (fail closed).
- Cookie-authenticated state-changing requests carry CSRF risk once origins are separated,
  so `SpaOriginGuardMiddleware` validates `Origin` (or `Referer` when `Origin` is absent)
  against the API host and `Cors:AllowedOrigins`, returning `403 ProblemDetails` on mismatch.
  When `Auth:EnforceOriginOnCookieMutations` is enabled (the default outside
  Development/Testing), cookie mutations without either header are also rejected.
  Bearer-authenticated machine requests (including `/mcp`) are exempt because they do not
  rely on ambient cookie credentials.
- `GET /auth/config` is a public, non-secret discovery endpoint returning only
  `{ localAccountsEnabled, oidcEnabled, headerFallbackEnabled }` booleans so the SPA can
  render the correct sign-in methods without probing protected endpoints.

## Consequences

- The API gains explicit CORS/CSRF surface that must stay allowlist-only; deployments that
  set `Cors:AllowedOrigins` take responsibility for the listed origins.
- Same-origin reverse-proxy deployments keep working unchanged: same-host `Origin` values
  always pass the guard, and no CORS configuration is required.
- Session cookie properties are unchanged (`HttpOnly`, `SameSite=Lax`, `Secure` outside
  Development/Testing); `Auth:AllowHeaderFallback` remains disabled by default (ADR 0043).
- The SPA still cannot be trusted: every authorization, RoE, scope, approval, and
  tenant-isolation decision stays server-side in `Trex.Api`.

## Verification

- `tests/Trex.Api.Tests/SpaBoundaryTests.cs` covers `/auth/config` flags, CORS header
  presence/absence for configured vs. unconfigured origins, and `403` rejection of
  cookie-authenticated mutations with a foreign `Origin`.
- Existing identity/account suites (`IdentityApiTests.cs`, `AccountLoginApiTests.cs`)
  continue to pass unchanged.
