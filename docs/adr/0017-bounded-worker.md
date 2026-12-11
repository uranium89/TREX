# ADR 0017: Bounded worker service

- Status: Accepted
- Date: 2026-12-11
- Issue: #25

## Context

Workers execute model-proposed actions. Duplicate workers must not run one intent concurrently,
and a worker must not bypass stop, RoE, scope, approval, budget, sandbox, evidence, or audit.
Crashes must not permanently strand running intents.

## Decision

- `IIntentClaimStore` claims one pending intent atomically with PostgreSQL
  `SELECT ... FOR UPDATE SKIP LOCKED` and a conditional status update. A second claim of the same
  intent returns null; concurrent workers receive different intents.
- `WorkerService.RunOnceAsync` acquires a `WorkGate` lease before claiming. It then claims one
  intent and operates under a token linked to caller cancellation and the stop/expiry lease.
- The worker prompt separates trusted intent/goal/target/class from nonce-framed untrusted
  graph observations. Model output is parsed strictly with `AgentProposalParser`.
- Every tool call (model-proposed or synthesized from the intent's trusted action/target) goes
  through `IGovernedToolDispatcher`; the worker never calls a tool/sandbox directly.
- A successful tool call writes a `Fact` exploration node and anchors it to the target host
  asset with evidence/provenance. Failed/denied calls write `Unknown`/`Denied` coverage.
- The loop is bounded by `MaxToolCalls`; approval-required, denied, failed, budget-exhausted,
  invalid-output, stop/cancel, and non-Running engagement states terminate the intent without
  expanding scope.
- Stale `Running` claims older than `StaleClaimAfter` and below `MaxAttempts` are returned to
  Pending for restart recovery. Attempts are persisted.
- Intent state updates are revision-guarded. All claim/completion/failure outcomes are audited.
- `RateLimitService` consumes the RoE rate-limit windows before each tool dispatch. Planner
  checks availability without consuming; worker consumes atomically and denies dispatch when
  a window is exhausted. The dedicated noise governor (#31) can extend this further.

## Consequences

- At-most-one execution per intent claim; retries are explicit and bounded.
- A tool failure produces a persisted observation and fails the intent rather than silently
  continuing or claiming success.
- Approval-required actions requeue the intent as Pending; after a matching human approval,
  the dispatcher resolves it and a later worker run resumes execution.
- Worker execution adapters (sandbox/evidence) are still ports; composition fails closed until
  M3/M4 implementations exist.

## Verification

- Worker tests cover successful claim/execute/observe, tool failure, approval-required,
  budget exhaustion, stop blocking, non-Running engagement, stale-claim recovery, cancellation,
  and audit records.
- PostgreSQL tests cover concurrent claims, duplicate-claim rejection, and stale recovery.
