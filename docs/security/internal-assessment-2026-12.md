# Internal security assessment — December 2026

**Status: internal pre-assessment. This is not the independent assessment required by #47
and must not be presented as one.** It was performed by the coding agent against the
repository, synthetic fixtures, and CI evidence. No external assessor, customer environment,
real model provider, or third-party target was used. A qualified independent reviewer must
still commission scope/Rules of Engagement, test the deployed system, rank findings, and retest
critical/high remediations.

- Assessment date: 2026-12-12
- Baseline: `main` at `b8b6795` (after #108, #109, and the M7 release/load work)
- Method: source review of identity, authorization, tenancy, audit, evidence, secrets,
  sandbox/egress, release, and deployment paths; threat-model cross-check; dependency,
  container, and secret scans; test/CI/load evidence review.

## 1. Scope

Reviewed:

- OIDC/session identity, header fallback, RBAC, tenant guards, separation of duties.
- Engagement state machine, Rules of Engagement, action approvals, budgets, kill switch.
- Audit chain, append-only behavior, tenant filtering, global-stop paths.
- Evidence capture, redaction, encryption, content addressing, signed bundles, retention.
- Secret store/envelope encryption and Vault Transit wrapping.
- Sandbox runner, egress proxy, DNS/private-address denial, tool catalog pinning.
- Release image, CI gates, SBOM/provenance/signing workflow, Helm/Compose deployment.
- Incident-response and decision-tracker documentation.

Not reviewed/tested:

- Live OIDC provider behavior, MFA, IdP lifecycle, or customer SSO configuration.
- Real model providers, provider contracts, or data-retention behavior.
- Live target scanning, exploit behavior, or third-party systems.
- A real Kubernetes cluster, managed PostgreSQL, object storage, or customer KMS/Vault.
- Denial-of-service against production ingress, WAF, or network infrastructure.
- A full independent code audit or penetration test.

## 2. Findings

| ID | Severity | Finding | Status | Evidence / action |
| --- | --- | --- | --- | --- |
| IA-01 | High | `Auth:AllowHeaderFallback` defaulted to `true`; a deployment that forgot to disable it would accept client-supplied `X-Actor-Id`/`X-Tenant-Id` as a human identity. | **Fixed** (#108 / PR #109) | Default now `false`; Development/tests opt in explicitly; regression test `ApiObservabilityTests.Header_identity_is_rejected_when_fallback_is_not_enabled`; ADR 0043. |
| IA-02 | High | Global-stop audit entries used the reserved `*` tenant, but the tenant query filter hid prior entries; a second global-stop event reused sequence 1 and failed the audit PK. | **Fixed** (#49 / PR #105) | Global audit queries bypass the tenant filter while still filtering `tenant_id = '*'`; regression test in `AuditLogTests`. |
| IA-03 | High | Clearing a global stop did not reset the in-memory cancellation registry's permanent `_globalStopped` flag, so new work stayed cancelled until process restart. | **Fixed** (#49 / PR #105) | `ClearAll()` invoked when the global stop is cleared; regression test in `KillSwitchServiceTests`; load-run recovery measured at ~5.9 ms. |
| IA-04 | Medium | Tenant isolation defaults to EF query filters; PostgreSQL RLS is an opt-in deployment script. A missing filter or raw SQL path could bypass tenant scoping. | Open — deployment condition | ADR 0032, `TenantIsolationTests`; document RLS requirement, validate in staging, consider making RLS default for multi-tenant deployments. |
| IA-05 | Medium | The signed release workflow has not been executed end-to-end with GitHub OIDC, GHCR, and cosign; no tag/release exists. | Open — human gate | Local Docker build, Trivy scan, SBOM, and install/upgrade/rollback verified; execute a human-approved dry run and release, then verify signatures/provenance. |
| IA-06 | Medium | Kubernetes install/upgrade/rollback and managed-PostgreSQL behavior were not tested on a real cluster. | Open — staging validation | Helm lint/template and a Compose install/upgrade/rollback passed; validate on a supported cluster and record evidence. |
| IA-07 | Medium | Backup/restore and disaster-recovery drills for PostgreSQL, encrypted evidence/archive storage, and KMS keys were not executed. | Open — operations | Run the documented backup/restore drill; record RPO/RTO and audit/evidence verification. |
| IA-08 | Medium | Real provider data handling, retention/training settings, and the opt-in live-provider smoke test were not exercised (no credentials/endpoints). | Open — procurement/deployment | Contract review and a bounded smoke test in an authorized environment; keep live smoke opt-in. |
| IA-09 | High | No independent platform assessment or penetration test has been performed. | Open — #47 blocker | This document is a pre-assessment only. Commission a qualified assessor; retest critical/high findings. |
| IA-10 | High | Compliance mappings are a draft and have not been reviewed by security/compliance/legal. | Open — #48 | See `docs/compliance/control-mapping.md`; complete the sign-off table and maintenance owner. |
| IA-11 | Low | Scope evaluation serializes an audit append per decision; p95 rose from ~120 ms at 8 clients to ~580 ms at 32 clients on the 2-vCPU reference host. | Open — performance | Documented in load results; batch/shard audit appends or add database capacity without dropping audit writes. |
| IA-12 | Low | Helm worker deployment is disabled until a dedicated worker entrypoint exists. | Accepted for now | Documented in ADR 0036/Helm values; do not enable until the entrypoint and drain behavior are implemented. |
| IA-13 | Low | General API edge rate limiting/WAF is deployment-owned; the app has domain rate limits but no universal request limiter. | Deployment condition | Document in the deployment guide; enforce at ingress/WAF. |
| IA-14 | Informational | PDF reporting is intentionally minimal and uses a replaceable renderer. | Accepted | Not a security issue; document output limitations. |

No additional critical code-level issues were identified in the reviewed paths beyond IA-01 to
IA-03. This is not proof of absence; the scope was not a full independent audit.

## 3. Verified controls

| Area | Evidence |
| --- | --- |
| Build/tests | Release build 0 warnings/errors; 627 tests passed, 1 opt-in live-provider skipped; `dotnet format --verify-no-changes` passed. |
| Dependencies | `dotnet list Trex.sln package --vulnerable --include-transitive` reported no vulnerable packages. |
| Container | Non-root `User=65534:65534`; Trivy 0 fixable HIGH/CRITICAL; Syft SPDX SBOM valid (130 packages). |
| CI | CodeQL, dependency review, CycloneDX SBOM, and container scan pass on `main`; required-check docs updated. |
| Identity/RBAC | OIDC validation tests, opaque session tests, RBAC matrix, tenant guard, separation of duties; fail-closed header fallback regression. |
| Tenancy | Cross-tenant denial tests for repositories and API paths; RLS script available. |
| Governance | Engagement/RoE/approval/policy/budget/kill-switch tests; load-run stop propagation and recovery. |
| Audit | Hash-chain, append-only trigger, concurrent append, tamper/deletion detection, global-stop chaining. |
| Evidence | Redaction, size limits, AES-256-GCM, content addressing, signed bundles, quote verification, retest append-only behavior. |
| Secrets | Envelope encryption, key-id binding, fail-closed missing key, Vault Transit wrapping tests. |
| Sandbox/egress | Digest-pinned image policy, internal network, proxy-only egress, DNS pinning, private-address denial, redirect re-validation. |
| Release | Pinned Dockerfile, Trivy gate, SPDX SBOM, provenance/SBOM settings, keyless signing workflow, install/upgrade/rollback verification. |
| Incident response | Role/severity/containment/disclosure/postmortem runbook drafted; contacts and tabletop pending. |

## 4. Residual risk register

| Risk | Likelihood | Impact | Mitigation | Owner | Review date |
| --- | --- | --- | --- | --- | --- |
| Independent assessment finds unknown high-risk issue | Medium | High | Commission #47 before GA; retain ability to disable assessment traffic via global stop | Human owner/security | Before GA |
| Tenant isolation bypass through a future raw-SQL path | Low | High | EF filter tests, code review, optional RLS; add RLS default for multi-tenant deployments | Platform/security | Next tenant change |
| Release signing/identity misconfiguration | Low | High | Human-approved dry run; verify cosign identity/provenance; protected tags | DevOps/security | Before first release |
| Backup/restore failure or key loss | Medium | High | Drill restore with KMS keys and evidence verification; document RPO/RTO | Platform/security | Before GA |
| Provider data handling mismatch | Medium | High | Contract review, data-flow review, opt-in live smoke | Security/legal | Before model access |
| Compliance claim overreach | Medium | High | Keep draft label; human review; no certification claim | Compliance/legal | Before external use |

## 5. External assessment handoff checklist (#47)

- [ ] Appoint a qualified independent assessor and name the assessment owner.
- [ ] Approve scope, Rules of Engagement, environment ownership, test windows, contacts, and
  data-handling rules before testing.
- [ ] Provide an explicitly authorized test environment; do not test public/third-party systems.
- [ ] Cover platform attack surface, authorization/scope enforcement, sandbox/egress, tenant
  isolation, evidence integrity, secrets/KMS, release supply chain, and operations.
- [ ] Severity-rank findings and reproduce only within authorized scope.
- [ ] Track each finding to remediation or formal, time-bound risk acceptance with an owner.
- [ ] Retest critical/high remediations and record residual risks before GA.
- [ ] Record the assessment report, retest evidence, and sign-off in the repository or a
  controlled evidence store (no customer data in git).

## 6. Conclusion

The internal review found and fixed three high-severity safety-control defects (header
identity fallback, global-stop audit chaining, and global-stop cancellation reset). The
remaining gaps are predominantly deployment validation, legal/compliance review, independent
testing, and operational drills. **The human owner recorded a time-bound GA risk acceptance on 2026-12-12**
([`risk-acceptance-2026-12.md`](risk-acceptance-2026-12.md)). #47 is dispositioned as accepted
residual risk until 2027-03-12, not as a completed independent assessment. Post-GA follow-up
#113 tracks the assessment, compliance review, deployment validation, and retest. If the
exception lapses, the GA claim must be withdrawn.
