# ADR 0026: Evidence-backed finding verification

- Status: Accepted
- Date: 2026-12-11
- Issue: #33

## Context

A model can propose any claim. A finding must not become Verified merely because an agent
says so; verification needs stored, integrity-checked evidence and an exact quote from it,
plus a human severity review. Original claims and evidence links must remain intact.

## Decision

- `Finding` records status (`Proposed`, `Verified`, `Rejected`), title/summary, CVSS v4
  vector and score, optional CWE, affected host/port, source kind and reference, timestamps,
  creator/verifier, and evidence references. `OriginalClaim` is captured at creation and is
  never rewritten.
- CVSS v4 vectors are structurally validated (v4 prefix, known metrics, required base
  metrics, no duplicates); scores must be 0.0–10.0 with one decimal. A model's severity is
  stored as `AgentProposed`; `Verify` requires a human-reviewed severity.
- `EvidenceReader` reads decrypted evidence through the AES-GCM boundary, re-hashes the
  plaintext, and rejects missing blobs, wrong tenant/engagement, tampering, and non-UTF-8
  bodies.
- `FindingService.VerifyAsync` requires an exact ordinal substring match of the quote in the
  integrity-checked content. Redacted content is matched as stored, so a quote of an
  original secret cannot verify a redacted finding.
- Verification appends an evidence reference and a `FindingTransition` (`Verified`) and
  writes an audit record containing the evidence id, content SHA-256, and a SHA-256 of the
  quote (never the raw quote). Failure attempts are audited as denied and leave the finding
  unchanged.
- Persistence uses `findings`, `finding_evidence`, and `finding_transitions`; optimistic
  concurrency is enforced with a revision token.

## Consequences

- A finding cannot transition to Verified without stored evidence and a matching quote.
- Original claims and evidence links are preserved; retests (#34) append.
- Severity is not accepted as verified without a human review record.
- Binary/non-UTF-8 evidence cannot be quoted for verification; a separate artifact
  verification path will be added if needed.
- Human review identity and separation-of-duties enforcement are extended in #37.

## Verification

- `FindingTests` covers status, reviewed severity requirement, immutable claim, vector/CWE/
  score/quote validation, and duplicate verification.
- `FindingServiceTests` covers exact quote matching (including Unicode), redaction
  interaction, missing/tampered/cross-engagement evidence, missing severity review, state
  preservation, transitions, and audit.
- `FindingRepositoryTests` covers PostgreSQL round-trip, evidence/transition persistence,
  optimistic concurrency, and tenant isolation.
