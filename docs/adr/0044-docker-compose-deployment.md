# ADR 0044: First-class Docker Compose deployment

- Status: Accepted
- Date: 2026-12-12
- Issue: #116

## Context

Operators need a repeatable single-host installation without assembling the API, web host, and
PostgreSQL manually. The current architecture has no independently deployable worker or
egress-proxy host, and the web host still uses a development header identity unless OIDC is
configured. A Docker deployment must not weaken the default-deny, tenant, audit, or egress
invariants just to make the stack start.

## Decision

- Add a root `compose.yaml` with PostgreSQL and the API by default; the web host is an optional
  `ui` profile.
- Use production-oriented, digest-pinned multi-stage `Dockerfile` and `Dockerfile.web` images
  with non-root users, read-only root filesystems, dropped capabilities, no-new-privileges,
  resource limits, health checks, and restart policy.
- Do not publish PostgreSQL. Bind API and web ports to `127.0.0.1` by default; remote exposure
  is an explicit reverse-proxy/TLS opt-in.
- Keep `Auth__AllowHeaderFallback=false` by default. OIDC is the production identity path; the
  header fallback is a localhost-only, explicitly enabled evaluation path.
- Read secrets from a git-ignored `.env` or an external secret provider; ship placeholders only.
- Use named volumes for PostgreSQL and reserved application data; `down` preserves volumes and
  a restart/persistence smoke test is part of CI.
- Do not mount the Docker socket and do not start assessment workers/proxies. The current
  architecture has no worker entrypoint, so assessment execution is fail-closed in this
  deployment.
- Verify readiness, restart persistence, and clean shutdown in `deploy/docker/smoke.sh`, which
  is also the release-pipeline install/upgrade/rollback check.

## Consequences

- Operators get a supported single-host path with safe defaults and explicit limits.
- Docker Compose is not HA and is not a security boundary; it does not authorize testing.
- The UI requires OIDC or the localhost fallback; the API remains the primary interface.
- Assessment execution remains unavailable until a dedicated worker/proxy entrypoint exists;
  adding one requires a separate design/ADR and must preserve sandbox/egress enforcement.
- Upgrade/rollback and backup/restore procedures are documented; migrations remain
  advisory-locked and forward-only with restore-based rollback when necessary.

## Verification

- `tests/Trex.Infrastructure.Tests/Deployment/DockerComposeDeploymentTests.cs` checks internal
  DB, localhost binds, hardening, volumes, no Docker socket, and fail-closed defaults.
- `docker compose --profile ui config --quiet` validates interpolation.
- `deploy/docker/smoke.sh` starts the stack, checks API/web readiness, creates synthetic
  governance data, restarts with volumes preserved, verifies persistence, and cleans up.
- CI runs the Compose smoke job and scans both images with Trivy.
- Release workflow builds, scans, verifies, and signs both API and web images.
