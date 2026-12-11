# ADR 0023: Per-host rate, burst, and concurrency governor

- Status: Accepted
- Date: 2026-12-11
- Issue: #31

## Context

Engagement-wide rate limits are necessary but insufficient: one host can be hammered by
parallel workers while the engagement budget remains available. Operators also need to
bound burst and concurrency, and transient 429/503 responses must not trigger unbounded
retries.

## Decision

- `HostIdentity.Normalize` produces one deterministic bucket per host:
  - trims and strips brackets, strips a trailing dot, lower-cases DNS names, validates DNS
    labels, and maps IPv4-mapped IPv6 literals to IPv4;
  - rejects URLs, userinfo, paths, wildcards, whitespace, and other ambiguous spellings.
- `HostNoisePolicy` is derived from the **approved RoE rate limits** using reserved names:
  - `host-rate` — requests per host per window (default 30/minute);
  - `host-burst` — short-window burst per host (default 10/second);
  - `host-concurrency` — concurrent requests per host (default 2, hard range 1–64).
  There is no model/tool input to these values.
- `HostNoiseGovernor.TryAcquireAsync` acquires a non-blocking concurrency slot, checks and
  consumes the durable per-host rate and burst counters, and returns an explicit reason.
  Limits are consumed before sandbox execution and released when the attempt ends.
- Rate and burst reuse the durable PostgreSQL engagement counters with host-specific
  buckets. Concurrency is process-local for now; distributed coordination belongs to the
  HA work in M5 (#40).
- `BoundedRetryPolicy` retries only 429/503, caps attempts (default 3), and uses bounded
  exponential backoff (default 200 ms, max 2 s). `GovernedToolDispatcher` applies this
  around sandbox execution and audits each retry.

## Consequences

- A single host cannot exceed its configured rate, burst, or in-process concurrency even
  when multiple workers share an engagement.
- Operators tighten limits with RoE rate-limit names; no schema migration is required.
- Throttling decisions and retries are visible in audit records with reasons.
- Process-local concurrency must be replaced or supplemented for multi-replica HA.

## Verification

- `HostNoiseGovernorTests` covers rate, burst recovery, concurrency acquisition/release,
  host normalization (DNS and IPv4-mapped IPv6), ambiguous host denial, cancellation,
  policy derivation, and bounded backoff.
- `GovernedToolDispatcherTests` proves 429/503 retries stop at the attempt bound and audit
  each retry.
