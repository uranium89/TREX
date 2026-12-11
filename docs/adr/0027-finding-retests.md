# ADR 0027: Append-only finding retests

- Status: Accepted
- Date: 2026-12-11
- Issue: #34

## Context

A retest must be as trustworthy as the original assessment. It needs current authorization,
scope, and policy approval, and it must never overwrite the original finding or evidence.

## Decision

- `FindingRetest` records one of `StillReproducible`, `Fixed`, or `CannotConfirm`, with
  timestamp, RoE authorization reference, method, tool version, actor, notes, and optional
  evidence reference.
- `StillReproducible` and `Fixed` require new evidence and an exact quote verified through
  `EvidenceReader` (decrypt, re-hash, UTF-8, redaction-aware). `CannotConfirm` requires an
  explanation and may omit evidence.
- `FindingRetestService` requires:
  - the finding is `Verified`;
  - a current approved RoE that is valid at the retest time;
  - a successful `ActionPolicyEvaluator` decision (scope + policy + approval) for
    `finding.retest` at the finding's asset;
  - matching evidence when supplied.
- A successful retest appends to `finding_retests` and a `Retest` transition, and writes an
  audit record. The original finding status, claim, and evidence are untouched.
- Denials (expired authorization, out-of-scope, policy/approval, evidence mismatch) are
  audited and rethrown; cancellation propagates without recording a result.
- Only verified findings can be retested.

## Consequences

- Retest history is complete and append-only; reviewers can see each authorization basis and
  method/tool version.
- Authorization expiry and scope changes automatically block retests.
- Retest execution does not itself invoke the tool; the caller must run the approved action
  and capture evidence first, then record the retest. A future host can wire this to the
  governed dispatcher.

## Verification

- `FindingRetestServiceTests` covers each result, missing evidence, quote mismatch, missing
  verification, expired RoE, out-of-scope target, approval-required policy, cancellation,
  audit, and immutable original claim.
- `FindingRepositoryTests` verifies retest persistence and that original evidence remains
  unchanged.
