# CI and supply-chain checks

CI is defined in [`.github/workflows/ci.yml`](../.github/workflows/ci.yml). It runs on every
push and on pull requests targeting `main`. CI never contacts a real model, a real
assessment target, or an external assessment service.

## Required checks

Configure these job names as required status checks in the repository ruleset or branch
protection for `main`:

| Check | What it enforces |
| --- | --- |
| `Build, test, format` | Locked restore, Release build, full test suite, and `dotnet format --verify-no-changes`. The architecture tests also verify documentation integrity: required open-source/wiki files exist (`Trex.Architecture.Tests/DocumentationTests`) and every relative Markdown link across the root docs and `docs/` resolves to an existing file or directory (external URLs skipped; fenced code blocks ignored). |
| `Frontend build, lint, and test` | `npm ci` from the committed lockfile, TypeScript strict typecheck, ESLint with `--max-warnings 0`, Vitest suite, and the Vite production build for `frontend/`. |
| `CodeQL` | C# code scanning with the `security-and-quality` query suite; results upload to code scanning. |
| `Dependency review` | Pull requests fail on newly introduced dependencies with high or critical advisories. |
| `CycloneDX SBOM` | A CycloneDX JSON SBOM is generated and uploaded as a workflow artifact for every run. |
| `Container scan` | The API and web images are built and scanned with Trivy; fixable high/critical findings fail the build. |
| `Pi bridge build, test, and scan` | `npm ci`, `npm audit --audit-level=high`, the pi-bridge typecheck/test suite, and a Trivy scan of the built sidecar image. |
| `Docker Compose smoke` | Compose configuration is validated, then the API/web/PostgreSQL stack starts with local fixtures, passes readiness, survives a restart with persistent data, and shuts down cleanly. |

`Dependency review` only runs for pull requests. The other checks run for both pushes and
pull requests.

Container scanning builds the API image from `Dockerfile` and the web image from
`Dockerfile.web`, then runs the pinned Trivy action
with the same `.trivyignore.yaml` exception policy as the release workflow. Release tagging
adds signing, SBOM publication, provenance, and install/upgrade/rollback verification; see
[`docs/release-engineering/release-process.md`](release-engineering/release-process.md).

## Local equivalents

Run the same core checks before pushing:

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

Run the browser end-to-end suite (builds the Compose stack, seeds synthetic
accounts, runs Playwright, tears everything down):

```sh
npm --prefix frontend run test:e2e:install   # one time: Chromium
./deploy/e2e/run.sh                          # full suite
./deploy/e2e/run.sh --grep smoke             # subset
```

### Browser proof runs locally, not in CI

The Playwright suite is **local-only by design**. CI does not run it: every spec
signs in against the real API, and the login rate limiter (10 attempts/minute
per account, plus per-client and global windows, `LoginAttemptLimiter`) makes a
shared runner a poor fit for a full multi-actor suite. CI instead enforces the deterministic gates above,
and the browser proof is produced locally by the author/agent and pasted into the
pull request (see [Agent proof contract](testing-playwright.md#agent-proof-contract)).

See [`testing-playwright.md`](testing-playwright.md) for modes, debugging, and the
spec-writing checklist.

Generate an SBOM locally:

```sh
dotnet tool install --global CycloneDX --version 6.3.2
dotnet CycloneDX Trex.sln -o artifacts -fn sbom.json -F Json
```

CodeQL and dependency review depend on GitHub's hosted analysis. Run them through a pull
request before merging. Do not weaken or skip a check to land a change.

## Dependency pinning

- NuGet versions are pinned centrally in `Directory.Packages.props`.
- `packages.lock.json` files are committed and CI restores with `--locked-mode`.
- GitHub Actions are pinned to full commit SHAs with the release tag in a comment.
- The CycloneDX tool version is pinned in the workflow.

When adding or updating a package, run `dotnet restore --force-evaluate`, commit the updated
lock file, and explain the change in the pull request.
