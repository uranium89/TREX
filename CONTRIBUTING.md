# Contributing to TREX

Thank you for your interest in TREX. This repository is a **clean-room** implementation
for **authorized defensive assurance only**. Please read
[.github/copilot-instructions.md](.github/copilot-instructions.md) before contributing —
its safety invariants are non-negotiable and every pull request is reviewed against them.

## Ground rules

- **Authorized use only.** TREX is for security assessments you are explicitly authorized
  to perform. Never test this software (or anything produced with it) against public or
  third-party targets without written authorization.
- **Clean room.** Do not copy, translate, or adapt third-party code, prompts, schemas, or
  expressive text. Contributions may be rejected on provenance grounds alone.
- **No weaponization.** Do not add exploit payloads, malware, persistence, stealth,
  credential theft, or weaponized exploit implementations. Assessment tools integrate
  only as approved, pinned entries behind governance and isolation controls
  (see `deploy/tools/catalog.json`).
- **No secrets in git.** Never commit credentials, tokens, signing keys, real target
  data, or `.env` files. Use placeholders such as `<local-only>` in examples.
- **Human-only work stays human.** Do not implement issues labeled `human-only`.
  Safety-critical, cryptographic, and PII-touching changes require focused tests and at
  least two human reviewers.

## Prerequisites

- .NET SDK 10 (see `global.json` for the exact feature band).
- Node.js 22 with npm (for `frontend/`).
- Docker (for Testcontainers-backed integration tests and the Compose smoke test).
- Chromium for Playwright (one time): `npm --prefix frontend run test:e2e:install`.

## Local setup and verification

Backend:

```sh
dotnet restore Trex.sln --locked-mode
dotnet build Trex.sln --configuration Release --no-restore
dotnet test Trex.sln --configuration Release --no-build
dotnet format Trex.sln --verify-no-changes --no-restore
```

Frontend:

```sh
cd frontend
npm ci
npm run typecheck
npm run lint
npm test
npm run build
```

Browser end-to-end tests (real stack: PostgreSQL + `Trex.Api` + built UI, seeded
synthetic accounts, torn down automatically). These run **locally only** — CI
enforces the deterministic gates and does not run this suite:

```sh
npm --prefix frontend run test:e2e:install   # one time: Chromium
./deploy/e2e/run.sh                          # full suite
./deploy/e2e/run.sh --grep <spec>            # relevant subset
```

Changes to authentication, routing, session handling, or persistence must include
the Playwright command and result in the pull request. See
[docs/testing-playwright.md](docs/testing-playwright.md).

All checks must pass with **0 warnings** — CI enforces the same commands (see
[docs/ci.md](docs/ci.md)). CI never contacts real models or real assessment targets, and
neither should your tests: use deterministic fixtures, mock model responses, and local
databases only.

## Dependency rules

- .NET package versions are pinned centrally in `Directory.Packages.props`; commit the
  regenerated `packages.lock.json` files (run `dotnet restore --force-evaluate` after
  changing pins) because CI restores with `--locked-mode`.
- Frontend dependencies are pinned by `frontend/package-lock.json`; commit lockfile
  updates with dependency changes.
- Do not add dependencies or services without a clear need and a security review. Pin
  container base images by `@sha256:` digest and GitHub Actions by full commit SHA.

## Architecture expectations

- Keep domain logic in `Trex.Domain` (framework-free) and use cases/ports in
  `Trex.Application`; infrastructure adapters live in `Trex.Infrastructure`; the only
  .NET composition root is `Trex.Api`. The React frontend (`frontend/`) talks to the API
  over HTTP only and is never an authorization boundary.
- Material changes to persistence, model access, isolation, or authorization require an
  ADR in [docs/adr/](docs/adr/) **before** implementation. ADRs are immutable history;
  supersede them with a new ADR instead of rewriting.
- Preserve the non-negotiable safety invariants in
  [.github/copilot-instructions.md](.github/copilot-instructions.md): deny by default,
  immutable approved RoE, non-self-approval, tenant isolation, audited stops, and
  redaction by default.

## Pull requests

- Keep PRs small and focused; use a draft PR for substantial work.
- Fill in the pull request template honestly: linked issue, type of change, the safety
  and architecture checklist, and the exact verification commands you ran.
- Update docs/ADRs and tests with behavior changes; never weaken a guardrail, test,
  analyzer, or CI check to make a change pass — report blockers instead.
- Do not bypass review requirements for safety-critical, crypto, or PII changes
  (two human reviewers minimum).

## Reporting bugs and vulnerabilities

- Ordinary bugs and feature requests: use the issue templates under
  `.github/ISSUE_TEMPLATE/`.
- Security vulnerabilities: follow [SECURITY.md](SECURITY.md) — **never** open a public
  issue for a security bug.
- Usage questions: see [SUPPORT.md](SUPPORT.md).

## Code of conduct

This project follows the [Contributor Covenant](CODE_OF_CONDUCT.md). Report unacceptable
behavior to the repository maintainers through GitHub (see the covenant for details).
