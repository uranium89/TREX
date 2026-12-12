# M7 GA risk acceptance (time-bound)

**Status: approved by the human owner as a time-bound governance exception. This is not a
certification, attestation, independent assessment, or legal opinion.**

- Decision date: 2026-12-12
- Expiry: 2027-03-12
- Owner: human owner (`uranium89`)
- Authority: the human owner selected "Record time-bound risk acceptance" in the agent session
  on 2026-12-12.
- Scope: M7 GA readiness gates #8, #47, #48, and the human gates in #62.
- Follow-up tracker: #113

## 1. Decision

The human owner accepts the residual risk of proceeding to GA readiness without completing:

1. an independent security assessment of TREX (#47), and
2. security/compliance/legal review of the control mapping (#48).

All agent-doable implementation, tests, load/SLO evidence, release engineering, and
documentation are complete. The missing work requires a qualified external assessor and human
legal/compliance reviewers, which are not available for this decision.

This acceptance is **time-bound and conditional**. It does not convert the control mapping
into a certification and does not permit claims of independent validation, SOC 2, ISO 27001,
or OWASP ASVS certification.

## 2. Accepted residual risks

| Risk | Why accepted | Condition / mitigation | Owner |
| --- | --- | --- | --- |
| Independent assessment not performed; unknown high-risk findings may exist | External assessor/procurement not available for this decision | Commission and complete #47 scope by 2027-03-12; keep global stop and authorization controls enabled; no real target/model traffic outside an approved RoE | Human owner/security |
| Compliance mapping not reviewed by security/legal; no attestation | Human compliance/legal review not available for this decision | Review the draft by 2027-03-12; do not claim certification; appoint a named maintenance owner | Human owner/compliance |
| Data-classification/retention legal basis not approved | Legal/privacy review not available | Keep minimization/retention controls enabled; complete legal review by expiry | Human owner/legal |
| Release signing/OIDC path not executed end-to-end | No release tag/tag approval yet | Execute a human-approved dry run and first release, then verify signatures/provenance/SBOM | DevOps/security |
| Kubernetes/managed-PostgreSQL deployment not validated on a real cluster | Cluster environment not available in this session | Validate Helm install/upgrade/rollback and managed DB behavior in staging before production | Platform |
| Backup/restore and DR not drilled | Representative infrastructure not available | Run the documented restore drill and record RPO/RTO before relying on archive/retention | Platform/security |
| Provider data handling/contract not verified | No provider credentials/contract review | Complete contract/data-flow review and an authorized live smoke test before model access | Security/legal |
| Incident contacts, legal disclosure timelines, and tabletop not set | Human staffing/legal input required | Complete the private roster, legal review, and tabletop by expiry | Security/legal |
| RLS is opt-in; tenant isolation relies on EF filters by default | Deployment model decision still pending | Require RLS for multi-tenant deployments or record a deployment-specific acceptance | Platform/security |
| Scope-audit serialization limits high-concurrency latency | Performance, not a safety bypass | Documented in load results; batch/shard audit appends or add DB capacity without dropping audit | Engineering |

## 3. GA conditions (must remain true)

- Default-deny scope, RoE/approval gates, budgets/rate limits, kill switch, tenant guards,
  audit, evidence integrity, and fail-closed identity behavior remain enabled.
- `Auth:AllowHeaderFallback` stays `false` outside local Development/tests.
- No real target, model, sandbox, multi-tenant production, or public evidence export is used
  without an approved RoE and the safety controls.
- No public claim of independent validation, certification, or compliance attestation.
- Release tags/releases require explicit human approval; release artifacts are signed and
  verified by digest.
- Security incidents follow `docs/operations/incident-response.md`; the global stop is
  available to a human operator.
- The post-GA follow-up #113 remains open and is reviewed at least monthly.

## 4. Expiry and review

This acceptance expires on **2027-03-12**. Before expiry, the human owner must either:

- complete the independent assessment and compliance review and retire this exception, or
- re-approve a new time-bound acceptance with updated conditions and owners.

If the exception lapses without re-approval, the GA claim must be withdrawn until the gates are
completed or re-accepted. The owner reviews progress monthly and records the review in #113.

## 5. Sign-off

| Role | Name | Date | Decision | Notes |
| --- | --- | --- | --- | --- |
| Human owner | `uranium89` | 2026-12-12 | Accept residual risk with conditions | Selected the time-bound risk-acceptance option in the agent session |
| Security reviewer (implementation gate) | Not obtained | | Accepted as residual risk | Two-human review gate not satisfied; this exception records the gap |
| Engineering/governance reviewer | Not obtained | | Accepted as residual risk | Two-human review gate not satisfied; this exception records the gap |
| Compliance/legal reviewer | Not obtained | | Accepted as residual risk | Mapping remains a draft; no certification claim |

## 6. References

- [Threat model](threat-model-v0.md)
- [Decision tracker](decision-tracker.md)
- [Internal pre-assessment](internal-assessment-2026-12.md)
- [Compliance control mapping (draft)](../compliance/control-mapping.md)
- [Incident response runbook](../operations/incident-response.md)
- [Release process](../release-engineering/release-process.md)
- [SLO and load results](../slo.md)
