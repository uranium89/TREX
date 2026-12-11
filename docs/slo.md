# Service-level objectives and load/soak testing

Status: M7 (GA readiness). These SLOs are internal engineering targets, not a purchased
availability commitment. Results are measured against synthetic, local-only fixtures.

## Objectives

| Area | SLO | Measured by |
| --- | --- | --- |
| API availability | ≥ 99.9% over a rolling 30-day window; load-test proxy: ≤ 0.1% request failures | API scenario error rate |
| Read latency | `GET /api/governance/engagements` and engagement detail p95 ≤ 300 ms, p99 ≤ 750 ms | API scenario |
| Authorization/scope latency | Scope evaluation p95 ≤ 250 ms, p99 ≤ 500 ms at the reference load | `scope.allow` and `scope.deny` metrics |
| Queue delay | Intent claim p95 ≤ 250 ms, p99 ≤ 750 ms; zero duplicate claims | Queue scenario |
| Stop propagation | A global stop blocks new work within 2 s; clearing a global stop allows work within 2 s | Kill-switch probe |
| Budget enforcement | At a 1-token/1-turn cap with 32 concurrent reservations, exactly one reservation is allowed | Budget scenario |
| Evidence capture | 8 KiB request + 8 KiB response capture p95 ≤ 750 ms, p99 ≤ 1.5 s; zero incomplete/failed captures | Evidence scenario |
| Soak stability | Error rate ≤ 0.1% and working-set growth ≤ 256 MiB over the soak window | Soak scenario |

## Reference environment and assumptions

The committed smoke result was measured with:

- 2 vCPU, 7.75 GiB RAM, Ubuntu 24.04.5 LTS, .NET SDK 10.0.405.
- PostgreSQL 17-alpine in a disposable Docker container on the same host.
- The API hosted in-process through `WebApplicationFactory` (no reverse proxy, TLS, or
  Kubernetes scheduling).
- 8 concurrent clients, synthetic governance data, literal IP targets (`127.0.0.1` allowed,
  `192.0.2.1` denied), no DNS, no model provider, and no external assessment traffic.
- Audit writes are per-tenant serialized by a PostgreSQL advisory lock; scope evaluation
  writes an audit entry for every decision.

A different host, database size, network path, or client concurrency changes the numbers.
Re-run the harness on the deployment hardware before publishing a capacity claim.

## Running the harness

```sh
# Fast smoke profile (defaults: 30 s API load, 60 s soak, 8 clients)
./deploy/load/run.sh

# Longer soak, explicit duration
./deploy/load/run.sh soak --duration-seconds 120 --soak-seconds 900

# Saturation probe (expected to breach read/scope SLOs on small hosts)
./deploy/load/run.sh smoke --concurrency 32 --duration-seconds 30 --skip-soak

# Skip Docker by using an existing PostgreSQL? Not supported: the harness creates an
# isolated disposable database so runs cannot touch an operator deployment.
```

The runner writes `artifacts/load/latest.json`, `artifacts/load/latest.md`, and a
timestamped copy. It exits non-zero when any SLO assertion fails. `artifacts/` is
git-ignored; the committed summary lives in
[`docs/operations/load-and-soak-results.md`](operations/load-and-soak-results.md).

## Interpretation and residual risk

- Passing means the stated objective held on that host, with mock data and no real target.
  It does not prove production capacity or third-party availability.
- The API scenario mixes reads with scope evaluation. Scope evaluation is the expensive
  path because it resolves the target and appends an audit entry.
- The soak scenario checks process memory and error rate; it does not replace long-running
  production observation or database growth monitoring.
- PostgreSQL connection count is sampled from `pg_stat_activity`; it is not a complete pool
  saturation metric.
- Tests never contact a real model, a public target, or a customer environment. Do not point
  the harness at an external endpoint.

## Recorded results

See [load-and-soak-results.md](operations/load-and-soak-results.md) for the committed smoke
and saturation runs, including observed bottlenecks and remediation notes.
