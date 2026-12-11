# ADR 0009: Non-authorizing engagement templates

- Status: Accepted
- Date: 2026-12-11
- Issue: #55

## Context

Operators repeat configuration across engagements: action-policy defaults, budgets, rate
limits, and tool profiles. Copying an approved engagement would carry authorization, signed
RoE documents, approvals, credentials, and scope into a new context. That would silently
reuse authority and violate the rule that every engagement needs its own reviewed RoE.

## Decision

- Store templates in `engagement_templates` with only non-authorizing fields: name, action
  policy defaults, optional budget defaults, rate limits, and selected tool profile names.
- Templates have no fields for RoE documents, signatures, approval state, scope, stop state,
  credentials, or an "approved" flag. This is enforced by the aggregate shape, not a runtime
  filter.
- Tool profiles are simple registry identifiers matching `^[A-Za-z0-9][A-Za-z0-9._:-]{0,199}$`
  and are rejected if they contain credential-like keywords. Paths, URLs, and key/value
  secrets are not template data.
- Template updates create a new version and increment a concurrency revision. Creation and
  updates are audited.
- Starting from a template always creates a **Draft** engagement. It records the exact
  `template_id` and `template_version` on the engagement, applies only action-policy
  defaults, and writes an audit record stating that an RoE is still required.
- Starting from a template does not create, copy, or approve an RoE, does not copy approvals,
  and does not copy stop state. The normal RoE draft, review, approval, scope, policy, and
  stop gates still apply.
- Current template version at the time of start is captured. Later template updates do not
  alter existing engagements.

## Consequences

- Operators can reuse configuration while every engagement still needs a fresh
  authorization and approval.
- Applying policy defaults creates an `action_policies` row for the new engagement; this is
  a configuration write, not authorization.
- Budget and rate-limit defaults are stored for later enforcement (#21/#31); they are not
  enforced in M1.
- If policy-default application fails after the Draft is created, the engagement remains a
  Draft with no authorization. The operator can retry; no work can start.
- Template history older than the current version lives in the audit trail rather than a
  separate history table.

## Verification

- Domain tests cover required action classes, version updates, budget validation, duplicate
  limits/profiles, and rejection of credential-like or path-like profiles.
- Service tests prove a template start produces a Draft, applies only policy defaults, writes
  no RoE, and still fails to Start without authorization.
- PostgreSQL tests cover template round-trip, version/concurrency updates, and engagement
  template-reference persistence.
