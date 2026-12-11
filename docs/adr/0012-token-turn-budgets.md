# ADR 0012: Token and turn budgets

- Status: Accepted
- Date: 2026-12-11
- Issue: #21

## Context

Model spend and agent turns need hard bounds that survive retries/restarts and cannot be
overspent by concurrent workers. Budgets are not authorization: they only stop progression
when a cap is reached.

## Decision

- A `BudgetPolicy` stores engagement and worker token/turn caps plus a wrap-up threshold
  percentage. Worker caps cannot exceed engagement caps.
- Accounting rows live in `llm_budget_usage` keyed by
  `(tenant, engagement, scope, worker_id)`. Engagement rows use an empty worker id.
- `EfBudgetAccountingStore` reserves a turn and estimated tokens in one transaction:
  - insert/reconcile cap rows with `ON CONFLICT ... DO UPDATE`;
  - conditionally update the engagement row, then the worker row, with
    `tokens_used + estimate <= token_cap` and `turns_used + 1 <= turn_cap`;
  - roll back if either update affects zero rows;
  - insert a `budget.reserved` row in `llm_budget_reservations`.
  Row locks serialize concurrent workers, so the cap cannot be exceeded by a race.
- `BudgetService` denies when no policy exists or a reservation fails. Near the cap it
  returns `WrapUpRequired` so planners/workers produce a bounded wrap-up; at the cap no new
  model call is allowed.
- `BudgetedLlmGateway` exposes the reservation decision (including `WrapUpRequired`) with the
  response. Planner restricts near-cap plans to wrap-up/report work; worker skips new tool
  calls and records a bounded wrap-up observation.
- `BudgetedLlmGateway` reserves before each call and reconciles after:
  - known provider usage replaces the estimate;
  - missing/estimated usage retains the estimate;
  - provider failures/cancellation reconcile conservatively with the estimate, and retries
    must reserve again.
- Reservations are idempotent to reconcile (a reconciled reservation is not applied twice).
  Actual usage can exceed an estimate; the overage is recorded and blocks future reservations.

## Consequences

- Spend survives restarts because usage and reservations are persisted, not process state.
- Accounting is conservative around provider failures: an unknown-cost failed request charges
  the estimate. This favors not overspending.
- Tool calls themselves are not budgeted here; the tool dispatcher/worker must reserve turns
  for model and tool progression as they are implemented.
- Budgets do not bypass governance, scope, approvals, or audit.

## Verification

- Unit tests cover policy validation, missing policy, exact cap, wrap-up threshold, reconcile,
  restart persistence, concurrent workers, budgeted gateway actual/estimate reconciliation,
  and budget exhaustion preventing provider calls.
- PostgreSQL tests cover durable accounting, concurrent reservations, worker caps, and
  reconciling actual usage above the estimate.
