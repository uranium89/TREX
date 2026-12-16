# Playwright end-to-end testing

Playwright is TREX's **proof harness**: it drives the real operator console in a
real browser against a real `Trex.Api` and a disposable PostgreSQL database. It
answers "does this actually work?" — something the jsdom unit tests and the
curl-based Compose smoke test cannot do on their own.

> **Agents:** if your change touches authentication, routing, session behavior,
> or any persistence path, jsdom-only evidence is **not** sufficient. Run the
> relevant specs **locally** and paste the exact command and result into the pull
> request "Verification" section (see [Agent proof contract](#agent-proof-contract)).
> CI does not run this suite.

## What to run for which change

| Change touches | Required evidence |
| --- | --- |
| Component rendering, props, formatting, pure logic | `npm --prefix frontend test` (Vitest, jsdom) |
| Auth, login/logout, redirects, session, navigation, API wiring, persistence | Vitest **and** `./deploy/e2e/run.sh --grep <spec>` (run locally) |
| Deployment wiring, images, Compose, Nginx proxying | `./deploy/docker/smoke.sh` (curl smoke) and/or the E2E suite |
| Docs only | No code evidence; explain why in the PR |

## Prerequisites

- Docker Engine with Compose v2
- .NET 10 SDK (the runner seeds accounts through `tools/Trex.Admin`)
- Node.js 22 with npm
- Chromium for Playwright (one time): `npm --prefix frontend run test:e2e:install`

## Run modes

### Compose mode (recommended; what CI runs)

One command builds the stack, seeds synthetic accounts, runs the suite, and tears
the stack down — volumes included — even on failure:

```sh
./deploy/e2e/run.sh                    # full suite
./deploy/e2e/run.sh --grep smoke       # subset (arguments forwarded to Playwright)
./deploy/e2e/run.sh --grep "authentication|operator shell"
TREX_SKIP_BUILD=1 ./deploy/e2e/run.sh  # reuse already-built images
```

The stack is isolated (`docker compose --project-name trex-e2e`) on loopback
ports: API `127.0.0.1:18080`, web `127.0.0.1:18081`, database
`127.0.0.1:15432` (all asserted bound to `127.0.0.1`). Header identity fallback
is **disabled**, so specs exercise the real `trex_session` cookie flow. It is
safe to run beside a normal `trex` stack.

Override with `TREX_API_PORT`, `TREX_WEB_PORT`, `TREX_E2E_DB_PORT`,
`TREX_DB_PASSWORD`, and `TREX_E2E_*_PASSWORD` as needed.

### Local-dev mode (headed debugging)

Start `Trex.Api` and seed the accounts yourself
([Getting Started](wiki/Getting-Started.md), Option B), then let Playwright start
Vite on `127.0.0.1:15173` and proxy `/api` + `/auth` to `VITE_API_TARGET`
(default `http://127.0.0.1:5202`):

```sh
npm --prefix frontend run test:e2e            # headless
npm --prefix frontend run test:e2e:headed     # watch it in a browser
npm --prefix frontend run test:e2e:ui         # Playwright UI mode / time travel
```

Seeded accounts (synthetic, disposable; passwords live only in
`deploy/e2e/run.sh` and `frontend/e2e/support/env.ts`):

| Email | Roles | Tenant |
| --- | --- | --- |
| `e2e-admin@example.com` | Admin | `default` |
| `e2e-operator@example.com` | Operator | `default` |
| `e2e-other@example.com` | Admin | `e2e-other` |

Never enable `Auth:AllowHeaderFallback` to make specs pass — the cookie login is
the behavior under test.

## Debugging a failure

1. Read the failing assertion and Playwright's locator log in the console output.
2. Open the HTML report: `npm --prefix frontend run test:e2e:report` (compose
   mode on CI: download the `playwright-report` artifact).
3. Inspect the trace (failure-only; contains DOM snapshots, network, and console):
   `npx playwright show-trace frontend/test-results/<test>/trace.zip`
4. Prefer re-running the single spec
   (`./deploy/e2e/run.sh --grep "<test name>"`) over the whole suite.

## Writing a new spec

Place specs in `frontend/e2e/`, reuse `frontend/e2e/support/` helpers, and follow
this checklist:

- [ ] **Real stack only.** No `page.route()` mocking of TREX APIs — that is what
      Vitest is for.
- [ ] **Web-first assertions.** `expect(locator).toBeVisible()`,
      `toHaveURL()`, `toHaveValue()`. Never `waitForTimeout` or sleeps.
- [ ] **Stable locators.** Role/label/text first, then the stable IDs already in
      the source (`#account-email`, `#drawer-name`, …). No XPath, no deep CSS.
- [ ] **Unique data per run.** The suite shares one disposable database with
      `workers: 1`; use UUID suffixes for names and never assert row order/counts.
- [ ] **Cookie-authenticated mutations** made through `APIRequestContext` need an
      explicit same-origin `Origin` header, or `SpaOriginGuardMiddleware` returns
      403.
- [ ] **Collect page errors.** `collectPageErrors(page)` and assert the array is
      empty at the end.
- [ ] **No persisted credentials.** The HttpOnly `trex_session` cookie is the only
      credential; assert storage stays empty via `expectNoBrowserStorage`, and
      never write `storageState` to disk.
- [ ] **Synthetic data only.** Fake hosts (`.lab.example`), synthetic secrets, no
      real target, model, or non-local endpoint.
- [ ] **Multi-actor flows** use separate `browser.newContext()` instances (see
      `frontend/e2e/roe-approval.spec.ts`), closed in `finally`.

## Flake policy

- Playwright runs with **zero retries**, so a flaky test fails every time it
  flakes instead of hiding behind a retry. Fix it in the same pull request.
- If a spec must be quarantined, mark it `test.fixme` with a linked issue and an
  owner. Never treat a retried pass as proof.

## Artifacts and data handling

Traces, videos, and screenshots are captured **on failure only** (they can
contain typed text, including the synthetic E2E passwords) and are uploaded to CI
as private artifacts with **7-day retention**. They must never be committed:
`frontend/test-results/`, `frontend/playwright-report/`, and
`frontend/blob-report/` are git-ignored. Never attach them to issues, PRs, or
external services.

## Why this runs locally, not in CI

The suite is **local-only by design**, and CI deliberately does not run it:

- Every spec signs in against the real API. The login rate limiter allows **10
  attempts per minute per account** plus separate per-client and global windows
  (`LoginAttemptLimiter`), and a shared CI runner retrying a multi-actor suite can
  exhaust them — which turns a proof tool into a flaky gate.
- CI already enforces the deterministic gates (`Build, test, format`, `Frontend
  build, lint, and test`, CodeQL, SBOM, container scan, Compose smoke). The
  browser proof is the human/agent step that shows the change actually works.

So the evidence model is: **run it locally, paste the command and result into the
pull request.** Reviewers may ask for a re-run; a red suite is never merged.

## Agent proof contract

A pull request that changes runtime behavior includes, under **Verification**:

```text
Playwright E2E — ./deploy/e2e/run.sh --grep "engagements"
  4 passed (27.7s)
```

Rules:

- Paste the **command** you ran and the **result summary** (spec names + counts,
  or the failing assertion and why it is unrelated). A claim without a command
  and outcome is not evidence.
- Prefer the smallest `--grep` that covers the change, but run the full suite
  (`./deploy/e2e/run.sh`) before merging changes that touch shared auth, seeding,
  or the runner.
- If a spec fails, fix the change or the spec — never weaken an assertion, retry
  count, or timeout to force green without explaining the reason in the PR.
- Never paste traces, videos, screenshots, or the HTML report: they can contain
  typed text. Describe the failure instead.

## Related

- [`frontend/e2e/README.md`](../frontend/e2e/README.md) — harness quick reference
- [CI and supply-chain checks](ci.md) — all required checks and local equivalents
- [`deploy/e2e/run.sh`](../deploy/e2e/run.sh) — the runner implementation
