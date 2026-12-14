# Playwright E2E tests

Real-browser tests for the TREX operator console, run against the real
`Trex.Api` and a disposable PostgreSQL database. Playwright specs live in
this directory (`frontend/e2e/`) and are **never** run by Vitest — the
Vitest/jsdom unit suite (`frontend/src/**/*.test.tsx`) and this suite are
separate harnesses with separate commands.

## Prerequisites

- Docker with Compose v2 (compose mode)
- .NET 10 SDK (the runner seeds accounts via `tools/Trex.Admin`)
- Node.js 22+, dependencies installed once:

```sh
cd frontend
npm ci
npm run test:e2e:install   # downloads Chromium (one time)
```

## Mode 1 — Compose stack (recommended, used by CI)

One command builds the stack, seeds accounts, runs the suite, and tears
everything down (volumes included):

```sh
./deploy/e2e/run.sh                 # full suite
./deploy/e2e/run.sh --grep smoke    # subset (args forwarded to Playwright)
```

The runner (`deploy/e2e/run.sh`) uses an isolated Compose project
(`trex-e2e`) on loopback ports — API `127.0.0.1:18080`, web
`127.0.0.1:18081`, database `127.0.0.1:15432` (override file:
`deploy/e2e/compose.e2e.yaml`) — with header-fallback identity **disabled**
so specs prove real account login. It is safe to run beside a normal
`trex` stack. Set `TREX_SKIP_BUILD=1` to reuse already-built images.

## Mode 2 — Local dev stack (headed debugging)

Start the API yourself (Option B in
[`docs/wiki/Getting-Started.md`](../../docs/wiki/Getting-Started.md)),
seed the accounts in the matrix below, then let Playwright start Vite:

```sh
# Terminal 1: PostgreSQL + Trex.Api on http://localhost:5202
# Terminal 2: seed accounts (Trex.Admin + accounts API, as in run.sh)
PLAYWRIGHT_BASE_URL=http://127.0.0.1:15173 npm --prefix frontend run test:e2e:headed
```

Without `PLAYWRIGHT_BASE_URL`, Playwright starts Vite itself on
`127.0.0.1:15173` and proxies `/api` + `/auth` to `VITE_API_TARGET`
(default `http://127.0.0.1:5202`). Headed/UI modes
(`npm --prefix frontend run test:e2e:ui`) are only sensible in this mode.

## Seeded accounts (synthetic, disposable)

| Email | Roles | Tenant | Used by |
| --- | --- | --- | --- |
| `e2e-admin@example.com` | Admin | `default` | approvals, account creation |
| `e2e-operator@example.com` | Operator | `default` | day-to-day flows |
| `e2e-other@example.com` | Admin | `e2e-other` | tenant-isolation checks |

Passwords are synthetic throwaway defaults defined in `deploy/e2e/run.sh`
(overridable via `TREX_E2E_*_PASSWORD` env vars) for a database that is
destroyed on exit. They are passed to `Trex.Admin` on stdin only and are
never production credentials. In specs, read them from
`frontend/e2e/support/env.ts` — never hard-code copies elsewhere.

## Rules for specs

- Talk to the real API. **No `page.route()` mocking** of TREX endpoints —
  that is what the jsdom suite is for.
- Web-first assertions only (`expect(locator).toBeVisible()`,
  `toHaveURL(...)`). **Never** `waitForTimeout` or sleeps.
- Locators: role/label/text first, then the stable IDs already in the
  source (`#account-email`, `#drawer-name`, …). No XPath.
- Unique data per run (e.g. engagement names with a UUID suffix); the
  suite shares one database with `workers: 1`.
- Collect `pageerror` events (`collectPageErrors` in `support/auth.ts`)
  and assert none occurred.
- The HttpOnly `trex_session` cookie is the only credential. Assert
  `localStorage`/`sessionStorage` stay empty (`expectNoBrowserStorage`);
  never persist `storageState` to disk.
- Traces/screenshots/videos are failure-only and git-ignored. They can
  contain typed text — never commit or share them outside CI artifacts.

## Debugging a failure

```sh
npm --prefix frontend run test:e2e:report   # HTML report (compose mode: download the CI artifact instead)
npx playwright show-trace frontend/test-results/<test>/trace.zip
```

The full testing guide (`docs/testing-playwright.md`) is added with the
CI wiring issue that completes this epic.
