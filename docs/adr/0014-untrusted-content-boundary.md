# ADR 0014: Untrusted content boundary

- Status: Accepted
- Date: 2026-12-11
- Issue: #26

## Context

Target responses, tool output, and transcripts are attacker-controlled. They may contain
instructions to change scope, reveal secrets, or invoke tools. Prompt framing is useful but is
not an enforcement mechanism; every authoritative decision remains in trusted code.

## Decision

- `UntrustedContentPolicy` wraps target/tool content in nonce-tagged begin/end frames with a
  source label. Content cannot visually close the frame: delimiter-looking text is escaped.
- Content is redacted with the audit redactor, bounded to 16 KB by default, and marked with
  `[TRUNCATED original=N]` when shortened. Source is a short identifier, not a secret.
- Trusted instructions (`AgentPrompts`) are separate system messages and never include
  untrusted content. Untrusted frames are user-role data.
- `AgentProposalParser` is strict:
  - maximum 64 KB JSON, depth 32, no comments/trailing commas;
  - root/objects must have only known properties; duplicate properties are rejected;
  - version must be 1; rationale/goal/tool names are length bounded;
  - targets must be concrete normalized host/port pairs; unknown kinds/classes are rejected;
  - tool arguments must be bounded JSON objects;
  - authority names (`scope`, `policy`, `budget`, `toolAllowlist`, etc.) are unknown and
    rejected. Even if accepted, they are not read by application code.
- Model proposals are data. Planner/worker must still pass every proposed action through
  trusted policy, scope, approval, budget, sandbox, evidence, and tool allowlist checks.
- Framing/validation is defense in depth; egress and policy enforcement remain authoritative.

## Consequences

- Prompt injection can change text, but cannot change authorization or dispatch by itself.
- Strict parsing rejects malformed/extra model fields rather than guessing intent.
- Large/nested output is bounded and truncated; callers should treat truncation as missing
  data and must not claim completeness.
- The parser does not execute anything; tool dispatch is a separate governed path (#27).

## Verification

- Tests cover nonce/source framing, delimiter escaping, redaction, truncation, trusted vs
  untrusted separation, valid proposals, malformed/duplicate/oversized output, unknown
  authority fields, invalid targets/classes/tool names, and adversarial content that must not
  alter a valid proposal.
