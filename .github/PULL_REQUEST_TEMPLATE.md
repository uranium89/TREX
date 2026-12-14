## Summary

<!-- What changed and why, in a few sentences. Link the motivating issue/ADR. -->

## Linked issue

Closes #

## Type of change

- [ ] feat — new feature or enhancement
- [ ] fix — defect or regression fix
- [ ] docs — documentation only
- [ ] ci/build/infra — pipeline, build system, or deployment config
- [ ] refactor/perf/test/chore — maintenance

## Safety & architecture checklist

- [ ] Safety invariants in `.github/copilot-instructions.md` are preserved (deny by
      default, immutable approved RoE, non-self-approval, tenant isolation, audited
      stops, redaction by default).
- [ ] No credentials, tokens, signing keys, passwords, RoE contents, or target data are
      logged, committed, placed in URLs, or stored in browser storage (`localStorage` /
      `sessionStorage`); the HttpOnly `trex_session` cookie remains the only credential.
- [ ] Domain/application purity preserved: `Trex.Domain` stays framework-free,
      `Trex.Application` gains no infrastructure/framework references, and no policy logic
      moved into the frontend.
- [ ] Tests are deterministic and offline: no real models, real targets, or non-local
      endpoints are contacted; fixtures are synthetic/local only.
- [ ] Docs and ADRs updated for behavior or architecture changes (ADRs are immutable —
      supersede, don’t rewrite).
- [ ] Dependency bumps committed with updated lock files (`packages.lock.json` via
      `dotnet restore --force-evaluate`, `frontend/package-lock.json`) and base images /
      actions remain digest/SHA pinned.

## Verification

<!-- Paste the exact commands you ran and their outcomes. CI runs these gates. -->

- [ ] `dotnet restore Trex.sln --locked-mode`
- [ ] `dotnet build Trex.sln --configuration Release --no-restore` (0 warnings)
- [ ] `dotnet test Trex.sln --configuration Release --no-build`
- [ ] `dotnet format Trex.sln --verify-no-changes --no-restore`
- [ ] `cd frontend && npm ci && npm run typecheck && npm run lint && npm test && npm run build`
- [ ] Playwright E2E — `./deploy/e2e/run.sh --grep <specs>` (real stack, Chromium): `<n>` passed — paste the command and result
- [ ] Not applicable (docs-only), with reasoning:

## Deployment notes

<!-- Rollout/rollback notes, config or secret changes, migrations. Write "None" if n/a. -->
