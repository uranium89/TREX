# ADR 0016: Durable planner service

- Status: Accepted
- Date: 2026-12-11
- Issue: #24

## Context

Planning is an event-driven step that can be retried after a crash or duplicate graph change.
It must create bounded, typed work without duplicating active intents, spending without a
budget, or trusting model authority fields.

## Decision

- `Plan` is keyed by `(tenant, engagement, plan-key)` where the key is a deterministic hash of
  the requested goal and graph version. Replanning the same goal/version returns the existing
  plan and intents without a second model call.
- `Intent` is keyed by `(tenant, engagement, dedup-key)`; the dedup key is a deterministic hash
  of kind, goal, target, and action. Duplicate proposals within a run and repeated plans are
  ignored.
- `PlannerService` requires an approved, currently valid RoE, a non-terminal engagement in
  Approved/Running, and no active stop. It reserves budget through `BudgetedLlmGateway` before
  calling the model.
- The prompt contains trusted goal/graph counts and a nonce-framed untrusted observation
  block. The model returns strict `AgentProposal` JSON; malformed/unknown-authority output is
  rejected.
- Each proposed action is validated against the exact engagement tool allowlist (tool version
  and action class from the trusted registry), the action policy/approval evaluator (unknown
  approval is recorded as RequireApproval, not consumed), and the scope engine. Denied or
  unallowlisted actions are dropped. Intent action classes always come from the tool registry.
- The plan persists only goal, graph version, model provider, rationale, and typed intents.
  Raw prompts/model context are not stored. Intent state is durable and has revision
  concurrency for worker claims/updates.
- Planner outcomes and denials are audited. A budget-exhausted or invalid-output result does
  not create a plan.

## Consequences

- Duplicate graph/state events are idempotent at the plan and intent level.
- A model can propose intents, but cannot add tools, scope, policy, budget, or approvals.
- Replanning with a new graph version can create new intents; the old plan remains for review.
- Planner triggering is an application call/event-loop concern; this ADR supplies the durable
  idempotent operation that a trigger invokes.
- Worker claiming/execution is #25.

## Verification

- Planner tests cover valid plans, idempotent replay, empty work, malformed output,
  unallowlisted actions, blocked engagement/stop, missing RoE, and budget exhaustion.
- PostgreSQL tests cover plan/intent round-trip, idempotent duplicate save, tenant lookup, and
  revision-guarded intent updates.
