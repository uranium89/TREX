# ADR 0007: Action classification and individual approvals

- Status: Accepted
- Date: 2026-12-11
- Issue: #17

## Context

Scope answers "may this target be contacted?" It does not answer "may this action run?" A
passive read and a destructive write against the same in-scope target need different
treatment. Model output cannot be trusted to classify its own actions or to claim approval.

## Decision

- Classify actions as `Passive`, `ActiveRead`, `ActiveIntrusive`, or `Destructive`. The
  class comes from the trusted tool registry (`TrustedAction`), never from a model or request
  body.
- Configure a per-engagement `ActionPolicy` with a mode for **every** class:
  `AutoAllow`, `RequireApproval`, or `Forbid`. Missing classes, unknown classes, or a missing
  policy fail closed.
- Evaluate the current approved RoE first. The action class must be in the RoE's permitted
  classes and the target must pass the default-deny scope engine.
- `Destructive` actions always require individual human approval, even if the policy says
  `AutoAllow`. They are denied if the RoE does not expressly permit `Destructive`.
- An approval is bound to one engagement, action name, class, target host, and port. It is
  decided by a human other than the requester (self-approval is rejected in the domain) and
  is single-use: consuming it increments a revision token, and a concurrent consumer loses
  with `ApprovalConcurrencyException`.
- Approval requests require a reason and expire. The default maximum lifetime is 24 hours.
  Expired, denied, consumed, mismatched, or missing approvals deny the action.
- Every action-policy decision is audited as Allowed, Denied, or ApprovalRequired with the
  action, target, policy version, and reason. Audit failure fails closed.
- Policy updates are versioned and audited. Stale writes fail with
  `ActionPolicyConcurrencyException`.

## Consequences

- The API and UI must request approvals explicitly; #51 owns the approval queue and
  pause/abort presentation. This ADR supplies the server-side authority.
- An approval is consumed at evaluation time. If dispatch then fails, the operator must
  request a new approval. This favors safety over convenience.
- Approval requests are not yet tied to a running engagement state check here; #18 owns the
  stop/time-window gate, and the composition root must call it before dispatch.
- Rate limits are recorded in the RoE but not enforced by this evaluator (#31).

## Verification

- Domain tests cover policy completeness, immutable version updates, unknown-class fail
  closed, approval state transitions, human-only decisions, self-approval rejection,
  expiry, single-use consumption, and target/action matching.
- Evaluator tests cover missing policy/RoE, forbidden and auto-allowed classes, class not
  permitted by the RoE, out-of-scope denial, approval-required outcomes, destructive
  override, matching and reuse, approval races, and audit failure.
- PostgreSQL tests cover policy round-trip/update concurrency and approval
  round-trip/consumption concurrency.
