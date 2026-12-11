# Recorded load and soak results

These runs used the harness in `tools/Trex.LoadRunner` and only synthetic data, an isolated
PostgreSQL container, literal IP targets, and an in-process API. No model provider, public
target, or customer environment was contacted. The full machine-readable reports were
written to `artifacts/load/` (git-ignored); the numbers below are copied from those reports.

## Environment

| Item | Value |
| --- | --- |
| Host | `coding-agent-vm`, 2 vCPU, 7.75 GiB RAM |
| OS / runtime | Ubuntu 24.04.5 LTS, .NET SDK 10.0.405 |
| Database | `postgres:17-alpine` in a disposable Docker container (29.1.3) |
| API hosting | In-process `WebApplicationFactory`; no reverse proxy or TLS |
| Topology | Single host; API, database, and load generator share CPU and memory |

## Smoke run (pass)

Command:

```sh
./deploy/load/run.sh smoke --duration-seconds 30 --soak-seconds 60 \
  --queue-items 200 --evidence-items 100 --seed-engagements 12
```

Started 2026-12-11T23:37:20Z, 8 concurrent clients, duration 30 s, soak 60 s.

| Scenario | Operation | n | Errors | p50 ms | p95 ms | p99 ms | max ms | SLO |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| API + authorization | `api.list` | 1,094 | 0 | 7.7 | 17.5 | 22.7 | 66.2 | PASS |
| | `api.detail` | 1,096 | 0 | 25.2 | 43.4 | 62.6 | 386.9 | PASS |
| | `scope.allow` | 1,094 | 0 | 88.2 | 121.0 | 150.7 | 194.4 | PASS |
| | `scope.deny` | 1,093 | 0 | 88.4 | 124.3 | 156.5 | 277.2 | PASS |
| Queue/stop/budget | `queue.claim` | 204 | 0 | 19.2 | 28.8 | 40.1 | 76.6 | PASS |
| Evidence | `evidence.capture` | 100 | 0 | 45.9 | 337.9 | 564.5 | 568.5 | PASS |
| Soak | `soak.read` | 8,526 | 0 | 3.1 | 6.3 | 9.5 | 29.5 | PASS |
| | `soak.scope` | 8,525 | 0 | 22.9 | 37.7 | 47.0 | 82.6 | PASS |

Control-plane measurements:

- 4,377 API requests with 0 errors (error rate 0.00%).
- 200 queue intents claimed, 200 unique, 0 claim exceptions.
- Global stop propagation: blocked before the stop response completed (0 ms after response).
- Recovery after clearing the global stop: 5.90 ms.
- 32 concurrent budget reservations at a 1-token/1-turn cap: exactly 1 allowed, 0 exceptions.
- 17,051 soak requests with 0 errors; working-set growth 12.95 MiB, managed heap growth −0.29 MiB.
- Sampled working set: 190.6–255.7 MiB; sampled PostgreSQL connections: 1–33; threads: 18–24.

## Saturation run (expected breach)

Command:

```sh
./deploy/load/run.sh smoke --concurrency 32 --duration-seconds 20 --skip-soak \
  --queue-items 400 --evidence-items 200
```

Started 2026-12-11T23:35:53Z. No errors occurred, but read/scope latency exceeded the SLOs:

| Operation | n | Errors | p50 ms | p95 ms | p99 ms | max ms | Result |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| `api.list` | 657 | 0 | 9.8 | 24.3 | 493.7 | 881.8 | p99 breach (750) |
| `api.detail` | 665 | 0 | 31.2 | 64.8 | 871.1 | 1,136.6 | p99 breach (750) |
| `scope.allow` | 657 | 0 | 433.0 | 586.6 | 1,184.2 | 1,417.1 | p95/p99 breach |
| `scope.deny` | 649 | 0 | 442.8 | 573.0 | 1,086.9 | 1,460.2 | p95/p99 breach |
| `queue.claim` | 416 | 0 | 81.4 | 144.9 | 175.1 | 213.1 | PASS |
| `evidence.capture` | 200 | 0 | 121.7 | 520.7 | 686.4 | 748.0 | PASS |

Control-plane checks still passed: 400/400 unique queue claims, stop propagation 1.55 ms,
recovery 6.35 ms, and exactly 1 of 32 budget reservations allowed. Working set peaked at
240.1 MiB with 33 sampled database connections.

## Bottleneck analysis and remediation

1. **Scope evaluation dominates at high concurrency.** Every allowed and denied decision
   appends an audit entry; the per-tenant advisory lock serializes those writes. At 8
   clients the p95 is ~120 ms, while at 32 clients it rises to ~580 ms. Mitigations:
   batch or buffer audit appends per tenant while preserving ordering and durability, shard
   the audit chain by engagement, or reserve extra database CPU for high-concurrency
   deployments. Do not drop audit writes to improve latency.
2. **Read endpoints were healthy at 8 clients** (p95 15–41 ms) but their p99 rose at 32
   clients because read work shares the same host and database with scope writes.
3. **Evidence capture stayed within its budget** in both runs. It performs two AES-256-GCM
   operations, two blob inserts, and a record insert per capture; it is not the first
   saturation point in this environment.
4. **Queue claims remain bounded.** `FOR UPDATE SKIP LOCKED` produced no duplicate claims at
   4 or 16 claim workers; claim latency rose with database contention but stayed under the
   SLO.

## Defects found and fixed during the runs

The harness exercises stop/clear and budget paths under real database state. Two latent
safety-control defects surfaced and were fixed with regression tests:

1. **Global-stop audit chaining failed under a tenant filter.** `EfAuditLog` read the
   previous entry through the tenant query filter. Global stop events use the reserved `*`
   tenant id, so the query returned no previous entry and reused sequence 1, violating the
   audit primary key. The audit log now ignores the filter for the global tenant while still
   filtering explicitly by tenant id (`AuditLogTests`).
2. **Clearing a global stop did not allow new work.** `CancelAll()` set a permanent
   in-memory `_globalStopped` flag with no reset path. A new `ClearAll()` is called when a
   global stop is cleared, so work acquisition resumes without a process restart
   (`KillSwitchServiceTests`).

Both are covered by the governance/infrastructure test suites and by the stop/recovery
measurements above.

## Limitations

- The harness measures one host with a local database; it does not measure network latency,
  reverse-proxy overhead, Kubernetes scheduling, or managed-PostgreSQL limits.
- The soak run lasted 60 s. A 15-minute or longer soak should be run before an operational
  capacity claim, using `./deploy/load/run.sh soak --soak-seconds 900`.
- The stop probe records the delay after the stop HTTP response; a zero means the stop was
  already visible to work acquisition by the time the response completed.
- Results are evidence for the stated SLOs on this host, not a guarantee of customer
  availability.
