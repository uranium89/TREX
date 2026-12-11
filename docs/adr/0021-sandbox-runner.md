# ADR 0021: Sandbox runner abstraction and Docker adapter

- Status: Accepted
- Date: 2026-12-11
- Issue: #28

## Context

M3 requires assessment workloads to run with least privilege in an isolated environment.
The runtime must have an explicit, replaceable boundary and must fail closed: a missing
Docker runtime or image cannot silently fall back to a host process.

## Decision

- Add `ISandboxRunner`/`ISandboxHandle` in `Trex.Application.Sandbox`. The contract covers
  create, execute with bounded output, wall-clock timeout/cancellation, stop, and dispose.
- Images are represented by `SandboxImage` and must be pinned as
  `repository@sha256:<64 hex>`. Mutable tags are rejected at construction.
- `SandboxLimits` enforces hard bounds on CPU, memory, PID count, and wall clock. Values
  outside the bounds are rejected.
- `DockerSandboxRunner` implements the contract using the Docker CLI:
  - a dedicated bridge network per engagement, labelled with tenant/engagement;
  - fresh one-shot container per execution with `--rm`;
  - non-root user, read-only root filesystem, `--cap-drop ALL`,
    `--security-opt no-new-privileges`, `--pids-limit`, memory/cpu limits, and a bounded
    `noexec` tmpfs;
  - labelled containers so stop/cleanup can remove every workload for an engagement;
  - network removal on stop/dispose;
  - explicit `SandboxException` for runtime/image failures.
- There is no local-process execution adapter. Production composition must register the
  Docker runner explicitly; otherwise tool execution stays fail-closed.

## Consequences

- Sandbox configuration is a pure, reviewable argument builder in
  `DockerSandboxCommandBuilder`, tested without a runtime.
- `DockerSandboxRunnerTests` exercise a real Docker runtime with a pinned BusyBox image,
  covering isolation, exit codes, output truncation, timeout, cancellation, cleanup, and
  unknown-image failure.
- Container images used by assessment tools must be pinned and scanned (see #30) before
  they can be allowlisted.
- The egress allowlist proxy (#29) will attach sandboxes to an internal network and become
  the only route to authorized targets.

## Verification

`dotnet test tests/Trex.Infrastructure.Tests --filter FullyQualifiedName~Sandbox` passes,
including the real-Docker integration tests.
