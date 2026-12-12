# ADR 0043: Fail-closed header identity fallback

- Status: Accepted
- Date: 2026-12-12
- Issue: #108

## Context

The M1 governance UI used `X-Actor-Id` / `X-Tenant-Id` as a development identity. M5 added
OIDC sessions and RBAC, but `ActorEndpointFilter` still defaulted
`Auth:AllowHeaderFallback` to `true`. A deployment that forgot the setting would accept a
client-supplied actor and tenant as a human identity, bypassing OIDC. The Helm chart set the
value to `false`, but the application default was fail-open.

## Decision

- The API default is `Auth:AllowHeaderFallback = false`. Governance requests require a valid
  session/OIDC identity; header-only identity returns 401.
- Local Development enables the fallback explicitly in `appsettings.Development.json` so the
  Blazor workspace can run without an IdP.
- Integration tests opt in explicitly in their test host. Tests that do not opt in verify the
  reject behavior.
- Production Helm continues to set the value to `false`. Any future deployment that needs the
  fallback must enable it deliberately and document the risk.

## Consequences

- A missing configuration now fails closed instead of silently trusting headers.
- Local UI development still works, but the fallback is visibly scoped to Development/tests.
- Deployments relying on header identity outside Development must set the flag explicitly;
  they should migrate to OIDC rather than doing so.

## Verification

- `ActorEndpointFilter` default is false.
- `ApiObservabilityTests` asserts a header-only governance request is rejected when the
  fallback is not enabled.
- `Trex.Api.Tests` enables the fallback explicitly in `ApiFactory`; the OIDC/session tests
  remain the production-path coverage.
