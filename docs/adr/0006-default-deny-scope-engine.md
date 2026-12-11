# ADR 0006: Default-deny scope engine

- Status: Accepted
- Date: 2026-12-11
- Issue: #16, threat-model decision tracker #62

## Context

Scope must be decided in trusted code, not by prompts or model plans. A scope decision is
only safe if it is explicit, deterministic, and bound to the addresses the network layer will
actually contact. DNS answers can change between decision and use (DNS rebinding).

## Decision

- Represent a target as one concrete `ScopeTarget` (host or IP literal plus one port).
  URL, wildcard, CIDR, whitespace, and malformed representations are rejected as targets.
- Match against the current **Approved** RoE only. Draft, Superseded, missing, or
  out-of-window versions are denied.
- Evaluate the denylist first. Any deny match wins regardless of allowlist order.
- Support only these rule types: exact domain, single leading `*` wildcard, IP address, and
  CIDR. Wildcards match subdomains but never the bare domain or lookalike suffixes.
- Resolve domain targets at decision time with no cache. The decision carries the resolved
  address set. The egress boundary must enforce that exact set and must re-evaluate when the
  decision TTL (default 30 seconds) expires.
- Bound resolution results (default 16 addresses). Empty, failed, or excessive resolution is
  denied.
- Return a structured `ScopeDecision` with allow/deny, reason, matched rule, resolved
  addresses, RoE reference, evaluation time, and expiry.
- Write every decision to the audit interface with outcome Allowed or Denied. Audit failure
  fails closed: the evaluator throws and no allow decision is returned.
- Invalid input never throws to the caller as a permissive path; it produces an audited deny.

## Consequences

- Resolving without a cache costs a DNS lookup per decision. This is deliberate; a stale
  cache would weaken rebinding defense.
- An attacker controlling DNS can still change answers, but each decision is bound to the
  answer observed at decision time and expires quickly.
- Scope enforcement at the egress proxy is still mandatory (#29). This engine is one layer.
- The rule model intentionally does not support arbitrary regex, URL paths, or ASN/geo
  scopes. Those would be ambiguous and harder to review.

## Verification

- Unit tests cover exact domains, wildcard boundaries, IPv4/IPv6, IPv4-mapped addresses,
  CIDR boundaries, ports, first-match ordering, malformed targets, and randomized non-matches.
- Application tests cover default deny, denylist precedence, expired/missing authorization,
  DNS resolution failure, DNS changes between decisions, address-count bounds, decision TTL,
  audit outcomes, and audit-failure fail-closed behavior.
- Infrastructure tests cover IP-literal resolution and invalid-host failure without external
  DNS dependencies.
