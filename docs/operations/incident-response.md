# Incident response and disclosure runbook

Status: drafted for GA readiness. The contact roster, legal disclosure timelines, and
tabletop exercise require human ownership; do not commit personal contact data to this
repository. They are accepted as residual risk under the time-bound
[GA risk acceptance](../security/risk-acceptance-2026-12.md) until 2027-03-12 and tracked in
#113.

## Scope

Covers suspected or confirmed incidents affecting TREX itself or an authorized engagement:
unauthorized access, tenant isolation failure, scope/approval bypass, kill-switch failure,
audit-chain failure, evidence tampering or disclosure, secret/key compromise, sandbox escape,
supply-chain compromise, and sustained denial of service.

## Roles

| Role | Responsibility |
| --- | --- |
| Incident Commander (IC) | Declares severity, owns the timeline, coordinates containment and communications. |
| Security Lead | Leads technical investigation, preserves evidence, decides on credential/key rotation with the IC. |
| Engineering Owner | Applies fixes, runs migrations/rollback, verifies recovery. |
| Communications/Legal | Owns external notices, contractual and regulatory deadlines, and disclosure approval. |
| Scribe | Records decisions, timestamps, evidence locations, and actions in the incident log. |

The private contact roster is maintained by the security owner outside the repository. Keep it
current and include an out-of-band channel that does not depend on the compromised platform.

## Severity

| Severity | Examples | Target response |
| --- | --- | --- |
| P0 Critical | Cross-tenant data access, unauthorized destructive action, audit chain broken, signing key compromised, active sandbox escape | Immediate containment; IC and Security Lead engaged; executive/legal notified. |
| P1 High | Scope/approval bypass contained to one engagement, evidence disclosure, sustained outage | Contain within the operating window; customer/legal notification assessment. |
| P2 Medium | Limited confidentiality/integrity impact, failed control with a safe fallback | Investigate and remediate on the normal engineering cadence. |
| P3 Low | Suspicious event with no confirmed impact, policy violation | Track, tune detection, close with a postmortem if warranted. |

## Detection and first 30 minutes

1. Confirm the report is within scope and preserve the original alert/message.
2. Open an incident log with UTC timestamps, reporter, systems, tenants, and engagements.
3. Do not delete logs, containers, database rows, or evidence. Snapshot where possible.
4. If assessment traffic may be involved, use the human-only **global stop**; do not clear it
   until the IC and Security Lead agree. Verify work acquisition is blocked.
5. If credentials or keys may be compromised, revoke sessions, rotate provider/KMS/webhook
   secrets, and invalidate affected tokens. Prefer rotation over waiting for root cause.
6. If tenant isolation is in doubt, isolate the affected tenant/engagement and deny access
   rather than leaving a potentially cross-tenant path open.

## Investigation

- Verify the audit hash chain for each affected tenant; a broken chain is itself a P0 finding.
- Verify signed evidence bundles and content hashes for affected findings. Do not trust a
  finding whose evidence quote or bundle fails verification.
- Review execution traces, tool dispatches, approvals, scope decisions, and budget records.
- Review proxy, sandbox, database, and deployment logs with redaction enabled.
- Record every command and artifact location in the incident log. Maintain chain of custody for
  evidence copies; do not modify the originals.
- Keep customer/target data out of the incident ticket unless the incident system is approved
  for that classification.

## Containment and recovery

- Prefer fail-closed actions: stop work, revoke access, disable an integration, or roll back
  the release.
- Use the release manifest and signed digest to identify the deployed artifact. Roll back the
  image; if the schema is not backward compatible, restore the database snapshot per the
  backup/restore runbook.
- Re-run verification after recovery: health, audit chain, sample evidence bundle signature,
  tenant isolation, kill switch, and a release smoke test.
- Do not re-enable real target/model traffic until the Security Lead and a second human
  reviewer approve and the fix has a regression test.

## Disclosure

- Legal/Communications decides whether notification is required, the recipients, and the
  deadline. Do not promise a timeline before legal review.
- Coordinate disclosure with affected customers and, where applicable, the assessor and
  upstream maintainers. Do not test or name third-party systems without written authorization.
- Publish a factual advisory after remediation: affected versions/digests, impact, detection,
  remediation, and verification steps. Do not include exploit details that increase risk.
- Preserve the right to delay technical detail until customers can update.

## Post-incident

- Hold a blameless postmortem within five business days for P0/P1 incidents.
- Record root cause, contributing factors, detection gaps, customer impact, and action items
  with owners and due dates.
- Add a regression test, threat-model/ADR update, or detection rule for each actionable cause.
- Update this runbook and the private contact roster after every exercise or incident.

## Exercises

- Run a tabletop exercise before GA and at least annually: cross-tenant exposure, audit-chain
  failure, leaked provider key, and a bad release rollback.
- Record participants, scenario, decisions, gaps, and follow-up owners. Do not commit personal
  data.

## References

- [`docs/security/threat-model-v0.md`](../security/threat-model-v0.md)
- [`docs/security/decision-tracker.md`](../security/decision-tracker.md)
- [`docs/operations/ha-and-backup.md`](ha-and-backup.md)
- [`docs/release-engineering/release-process.md`](../release-engineering/release-process.md)
