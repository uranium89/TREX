# CI and supply-chain checks

CI is defined in [`.github/workflows/ci.yml`](../.github/workflows/ci.yml). It runs on every
push and on pull requests targeting `main`. CI never contacts a real model, a real
assessment target, or an external assessment service.

## Required checks

Configure these job names as required status checks in the repository ruleset or branch
protection for `main`:

| Check | What it enforces |
| --- | --- |
| `Build, test, format` | Locked restore, Release build, full test suite, and `dotnet format --verify-no-changes`. |
| `CodeQL` | C# code scanning with the `security-and-quality` query suite; results upload to code scanning. |
| `Dependency review` | Pull requests fail on newly introduced dependencies with high or critical advisories. |
| `CycloneDX SBOM` | A CycloneDX JSON SBOM is generated and uploaded as a workflow artifact for every run. |

`Dependency review` only runs for pull requests. The other checks run for both pushes and
pull requests.

Container scanning is deliberately absent until the repository contains a container image.
The first Dockerfile must land with a pinned Trivy (or equivalent) image scan job in the same
pull request.

## Local equivalents

Run the same core checks before pushing:

```sh
dotnet restore Trex.sln --locked-mode
dotnet build Trex.sln --configuration Release --no-restore
dotnet test Trex.sln --configuration Release --no-build
dotnet format Trex.sln --verify-no-changes --no-restore
```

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
