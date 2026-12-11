# ADR 0020: Local lab E2E, planner triggers, and approval resume

- Status: Accepted
- Date: 2026-12-11
- Issue: #25, #24

## Context

M2 needed a demonstrable local runtime path, not only fakes: real loopback MCP/tool transport,
real sandbox/evidence adapters, event-driven planner wake-up, and a resume path after an
action requires human approval.

## Decision

- Add local-lab adapters:
  - `McpToolSandbox` executes through the registered MCP server/remote tool via `IMcpClient`.
  - `LocalFileToolEvidenceCapture` writes evidence JSON to a local directory and returns a
    `local-file:` reference.
  - `AddTrexLocalLabTools` composes these for local-lab use. They are not the production
    sandbox/evidence boundary; production composition stays fail-closed until M3/M4.
- Extend the PostgreSQL end-to-end test to start a loopback HTTP MCP fixture, use real
  `DnsScopeResolver` for `localhost`, the real governed dispatcher, the MCP sandbox, and local
  file evidence. The deterministic mock remains the only model. No external network is used.
- Add `PlannerTriggerBuffer`/`PlannerTriggerService`: graph/state changes enqueue a trigger and
  a host can call `ProcessNextAsync`/`ProcessAllAsync`. Plan idempotency prevents duplicate
  intents from repeated events.
- Approval-resume:
  - `GovernedToolDispatcher` auto-resolves an approved, matching, unexpired individual
    approval when the caller did not supply one.
  - Worker on `RequireApproval` requeues the intent as Pending and records an audit entry.
  - A later worker run can claim the intent, resolve the approval, and execute.
- Rate limits are consumed by the governed dispatcher only after policy allows the action, so
  approval-required calls do not spend an action slot.

## Consequences

- The local E2E demonstrates the full planner→intent→worker→MCP→sandbox→evidence→graph/audit
  path without external services.
- Triggering is an explicit in-process buffer; a durable event bus/scheduler remains a host
  concern.
- Approval resume is retry-based: the intent is requeued and re-run after human approval.
- Live provider verification remains an opt-in test requiring credentials.

## Verification

- Local E2E test asserts MCP call count, deterministic mock call count, complete intent,
  graph asset/node/anchor, local evidence file existence, audit records, budget usage, and
  rate-limit counter.
- Planner trigger test processes graph/state-change events and proves one model call/one plan.
- Worker approval test proves approval-required requeue and subsequent successful resume.
- Dispatcher rate-limit test proves exhausted limits deny before sandbox execution.
