# ADR 0031: OIDC identity, RBAC, and server-side sessions

- Status: Accepted
- Date: 2026-12-11
- Issue: #37

## Context

Enterprise deployments need SSO, least-privilege roles, server-side authorization, secure
sessions, and separation of duties. A client-supplied header is not an authentication
mechanism.

## Decision

- Validate OIDC ID tokens with `Microsoft.IdentityModel` using authority discovery/JWKS,
  issuer/audience/lifetime/signature checks. Roles and tenant are read only from validated
  claims.
- Map five roles (Admin, EngagementLead, Operator, Reviewer, Auditor) to explicit
  capabilities. Unknown roles are ignored; no role denies access.
- Issue an opaque random session token after token exchange; store only its SHA-256. Sessions
  have a bounded lifetime, are revocable, and are looked up server-side on every request.
- `POST /auth/oidc/exchange`, `POST /auth/logout`, and `GET /auth/me` implement the session
  lifecycle. Cookies are HttpOnly, Secure outside development/testing, and SameSite=Lax.
- `ActorEndpointFilter` prefers the session identity and only permits the header fallback
  when `Auth:AllowHeaderFallback` is explicitly enabled (disabled by default; local
  Development/tests opt in). See ADR 0043.
- `CapabilityEndpointFilter` returns 401/403 server-side. New endpoints must declare a
  capability.
- Separation of duties is enforced in the approval domain and `SeparationOfDuties`.

## Consequences

- Tokens and session secrets are never returned in response bodies or logged.
- Role changes require a new session/token; revocation takes effect server-side immediately.
- The current governance endpoints retain an explicitly enabled development header fallback
  for local M1/M2 compatibility; production keeps it disabled and uses sessions. See ADR 0043.
- Cross-tenant enforcement is extended in #38.

## Verification

- Role-matrix, capability-denial, cross-tenant, and self-approval tests.
- OIDC validator tests for valid, expired, wrong-audience, missing-role/tenant, and tampered
  tokens.
- Session tests for creation, hashed storage, expiry, revocation, and invalid tokens.
- API tests for exchange, `/auth/me`, admin capability, operator 403, unauthenticated 401,
  invalid token, and logout revocation.

## Revision 2026-12-12

The header fallback is now disabled by default and must be enabled explicitly for local
Development/tests. See [ADR 0043](0043-fail-closed-header-identity.md) and issue #108.
