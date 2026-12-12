# Compliance control mapping (draft)

**Status: draft evidence package. Not a certification, attestation, or legal opinion.**
Prepared with automation assistance for issue #48. A human security/compliance reviewer and
legal owner must validate scope, applicability, evidence sufficiency, and residual-risk
acceptance before this can be represented to a customer or auditor.

- Product: TREX
- Mapping version: 0.1 (2026-12-12)
- Reference sets: SOC 2 Trust Services Criteria, ISO/IEC 27001:2022 Annex A, OWASP ASVS 4.0.3
  Level 2
- Product owner: human owner (`uranium89`) until a named compliance owner is appointed
- Maintenance cadence: review at least quarterly and on every release that changes identity,
  tenancy, evidence, audit, crypto, release, or deployment controls.

## 1. Scope and responsibilities

TREX is self-hosted defensive-assurance software for authorized assessments. The repository
provides application controls and implementation evidence. The customer/operator owns the
hosting environment, identity provider, network, database, object storage, KMS, SIEM,
backups, and personnel controls.

| Responsibility | TREX repository | Customer/operator |
| --- | --- | --- |
| Application authorization, tenant filters, kill switch, audit, evidence integrity | Yes | Configure and verify |
| OIDC provider, MFA, user lifecycle, role assignment | Integration support | Yes |
| Host/container runtime, kernel, network policy, TLS ingress | Reference Helm/Compose configuration | Yes |
| Database/object-store encryption, backups, PITR, WORM/retention | Application-level support | Yes |
| KMS/secret store, key custody and rotation | Interface and documentation | Yes |
| SIEM, alerting, incident staffing, legal notification | Signed webhook/SIEM export | Yes |
| Vulnerability remediation of the deployed image | Release scanning and pipeline | Patch cadence and change control |
| Independent assessment and certification | Evidence package | Commission and approve |

## 2. SOC 2 Trust Services Criteria mapping

Applicable criteria are mapped below. "Support" describes product capabilities; it is not a
claim that the criterion is met for a particular organization.

| Criterion | TREX support | Evidence | Gaps / owner |
| --- | --- | --- | --- |
| CC1 Control environment | Five-role RBAC, separation of duties, default-deny capabilities, human-only stop/clear, documented governance | [`IdentityContracts.cs`](../../src/Trex.Application/Identity/IdentityContracts.cs), `IdentityAuthorizationTests`, `KillSwitchServiceTests`, [identity-and-rbac.md](../security/identity-and-rbac.md) | Formal org chart, HR screening, and security training are customer responsibilities. Human compliance owner to confirm. |
| CC2 Communication | Security docs, threat model, decision tracker, incident runbook, release verification instructions, API problem details without secrets | [`docs/security`](../security), [`docs/release-engineering`](../release-engineering), `GovernanceExceptionHandler` | Customer support boundaries and external notification templates still need human approval. |
| CC3 Risk assessment | Threat model, risk register, ADR/decision tracker, release and load-test evidence | [threat-model-v0.md](../security/threat-model-v0.md), [decision-tracker.md](../security/decision-tracker.md), [load results](../operations/load-and-soak-results.md) | Independent assessment #47 and formal risk acceptance remain human gates. |
| CC4 Monitoring | OpenTelemetry traces/metrics, redacted structured logs, tamper-evident audit, SIEM export, webhook delivery audit, CI/CodeQL/Trivy | `AuditLogTests`, `SiemStreamingServiceTests`, `WebhookDispatcherTests`, `Trex.Observability.Tests`, CI workflow | Production alert routing, retention, and SIEM onboarding are deployment responsibilities. |
| CC5 Control activities | Default-deny scope, RoE approval, action approvals, budgets/rate limits, kill switch, tenant guards, signed webhooks | `ScopeEvaluator` tests, `ActionPolicyEvaluatorTests`, `BudgetAccountingTests`, `KillSwitchServiceTests`, `WebhookDispatcherTests` | Control operation must be evidenced per customer engagement. |
| CC6 Logical and physical access | OIDC validation, opaque server-side sessions, RBAC, tenant-isolated EF filters, optional PostgreSQL RLS, fail-closed header fallback | `OidcTokenValidatorTests`, `SessionServiceTests`, `TenantIsolationTests`, ADR 0031/0032/0043, `ApiObservabilityTests` | Physical access is customer-owned. RLS is opt-in; EF filters are the default. Named security reviewer to validate. |
| CC7 System operations | Advisory-locked migrations, append-only audit, retention/legal hold, archive/restore, HA/PDB/network policy, incident runbook | `PostgresDatabaseMigratorTests`, `RetentionServiceTests`, `ArchiveServiceTests`, `HelmChartTests`, [ha-and-backup.md](../operations/ha-and-backup.md) | Backup/restore and DR drills are documented but not executed against customer infrastructure. |
| CC8 Change management | GitOps workflow, PRs, required CI, CodeQL, dependency review, container scan, signed release pipeline, migration warnings | [SF.MD](../../SF.MD), [CI docs](../ci.md), [release process](../release-engineering/release-process.md), release workflow | Branch protection/ruleset configuration is repository-owner responsibility. No release has been published under this pipeline yet. |
| CC9 Risk mitigation | Vulnerability gates, exception expiry policy, signed artifacts, kill switch, fail-closed configuration, incident response | `.trivyignore.yaml`, `ReleaseArtifactTests`, `KillSwitchServiceTests`, [incident-response.md](../operations/incident-response.md) | External assessment findings and time-bound risk acceptances are pending #47. |
| A1 Availability | HA chart, HPA/PDB, readiness/liveness, advisory-lock leadership, SLO/load/soak harness | `HelmChartTests`, [SLOs](../slo.md), [load results](../operations/load-and-soak-results.md) | Capacity claims are limited to the documented 2-vCPU reference host; multi-node and managed-DB behavior need staging validation. |
| C1 Confidentiality | AES-256-GCM evidence encryption, redaction, tenant isolation, secret store/envelope encryption, signed bundles, egress controls | `EvidenceCaptureServiceTests`, `EnvelopeEncryptionTests`, `SecretServiceTests`, `EgressProxyServerTests` | Customer KMS/Vault integration and key custody are deployment responsibilities. |
| PI1 Processing integrity | Content-addressed evidence, SHA-256 verification, exact-quote finding verification, append-only retests, signed bundles, audit chain | `EvidenceCaptureServiceTests`, `EvidenceBundleTests`, `FindingServiceTests`, `AuditLogTests` | Findings/evidence must be verified per engagement; product supports but does not guarantee target truth. |
| P Privacy | Evidence minimization/redaction, retention and legal holds, tenant-scoped access, no raw-content logging by default | `EvidenceAccessServiceTests`, `RetentionServiceTests`, redaction tests, ADR 0028/0034 | Data-classification schedule, legal basis, and privacy notice require legal review (#48). |

## 3. ISO/IEC 27001:2022 Annex A mapping

| Control theme | Relevant controls | TREX support and evidence | Gaps / owner |
| --- | --- | --- | --- |
| Organizational (A.5) | 5.1 policies, 5.7 threat intelligence, 5.10 acceptable use, 5.15 access control, 5.17 authentication, 5.23 cloud services, 5.24-5.26 incident, 5.28 evidence, 5.29-5.30 continuity, 5.31 legal, 5.34 privacy, 5.36 compliance | Security docs, threat model, ADRs, access/RBAC, OIDC, incident runbook, audit/evidence, retention, HA/backup docs | Formal policy ownership, threat-intelligence feed, supplier/cloud agreements, legal register, and privacy review are human/customer responsibilities. |
| People (A.6) | 6.3 awareness/training, 6.4 disciplinary, 6.6 confidentiality agreements | Role documentation and acceptable-use guidance | No HR/training/screening controls in the product. Customer/employer responsibility; compliance owner to document. |
| Physical (A.7) | 7.4-7.7, 7.10-7.14 | Container/Helm non-root, read-only filesystem, no host mounts; cloud/physical controls are deployment-owned | Physical and environmental controls are entirely customer/provider-owned. |
| Technological (A.8) | 8.1 endpoints, 8.2 privileged access, 8.3 information access, 8.4 source code, 8.5 secure auth, 8.6 capacity, 8.7 malware, 8.8 vulnerabilities, 8.9 configuration, 8.10 deletion, 8.11 masking, 8.12 DLP, 8.13 backup, 8.14 redundancy, 8.15 logging, 8.16 monitoring, 8.17 clocks, 8.18 utilities, 8.19 install, 8.20-8.22 networks, 8.23 filtering, 8.24 crypto, 8.25-8.29 SDLC/testing, 8.31 environments, 8.32 change, 8.33 test data, 8.34 audit protection | RBAC/sessions, tenant filters, repositories, secret store/KMS, AES-GCM/ES256/HMAC, audit/logging/redaction, retention, Helm network policy/PDB/HPA, CI/CVE/CodeQL/Trivy/SBOM, signed releases, synthetic test data | Malware protection is limited to scanning/signed images, DLP is partial (redaction/egress), clock sync and endpoint hardening are host-owned, backup/restore drills and independent testing are outstanding. |

## 4. OWASP ASVS 4.0.3 Level 2 mapping

Update this table to the current ASVS version during human review; chapter identifiers below
use ASVS 4.0.3.

| Chapter | TREX support and evidence | Gaps / owner |
| --- | --- | --- |
| V1 Architecture, design, threat modeling | Layered architecture, threat model, ADRs, decision tracker, architecture tests | Independent design review and two-human threat-model sign-off pending. |
| V2 Authentication | OIDC token validation (issuer/audience/signature/lifetime), opaque server sessions, fail-closed header fallback | MFA, account recovery, and IdP policy are customer/IdP responsibilities. No local password authentication. |
| V3 Session management | Server-side session hashes, expiry, revocation, HttpOnly/Secure/SameSite cookies | Session fixation/rotation tests exist; client certificate/session binding not implemented. |
| V4 Access control | Five-role RBAC, capability filters, tenant guard, separation of duties, default-deny scope | RLS opt-in; authorization matrix review by human reviewer recommended. |
| V5 Validation and sanitization | Domain validation, JSON schema for model output, untrusted-content framing, bounded payloads | No systematic fuzzing of all parsers; scope/parser property tests exist. |
| V6 Cryptography | AES-256-GCM evidence, ES256 bundles, HMAC-SHA256 webhooks, envelope encryption, key ids | No formal cryptographic review; production KMS/Vault integration is deployment-owned. |
| V7 Error handling and logging | Problem details without secrets, redacting JSON logs, append-only audit, audit-write fail-closed | Production log retention/alerting is customer-owned. |
| V8 Data protection | Encryption at rest, redaction, minimization, retention/legal hold, tenant scoping | Data classification/legal basis and customer DLP are pending. |
| V9 Communication | OIDC HTTPS metadata requirement, TLS at ingress, signed webhooks/SIEM exports | Application does not terminate TLS; ingress/TLS configuration is deployment-owned. |
| V10 Malicious code | Pinned dependencies/actions/images, CodeQL, Trivy, SBOM, dependency review, signed releases | No runtime RASP; customer supply-chain controls still apply. |
| V11 Business logic | Engagement state machine, RoE/approval gates, budgets/rate limits, kill switch, retest workflow | Anti-automation/abuse detection at the API edge is not a general rate limiter. |
| V12 Files and resources | Evidence size limits, content-addressed storage, browser-capture restrictions | Arbitrary file upload/AV scanning is not a product feature. |
| V13 API and web service | ASP.NET Core routing, auth filters, tenant-scoped endpoints, problem details, OpenAPI export | General API rate limiting/WAF is deployment-owned; no public API gateway in the repo. |
| V14 Configuration | Non-root/read-only container, secret references, fail-closed defaults, Helm network policy, no secrets in values | Full configuration validation and environment drift detection are deployment-owned. |

## 5. Evidence index

| Evidence | Location |
| --- | --- |
| Threat model and decision tracker | `docs/security/threat-model-v0.md`, `docs/security/decision-tracker.md` |
| Identity/RBAC and fail-closed fallback | `docs/security/identity-and-rbac.md`, ADR 0031/0043, `IdentityAuthorizationTests`, `ApiObservabilityTests` |
| Tenant isolation | `docs/security/tenant-isolation.md`, ADR 0032, `TenantIsolationTests` |
| Evidence integrity/encryption | `docs/security/evidence-*.md`, ADR 0025/0029, `EvidenceCaptureServiceTests`, `EvidenceBundleTests` |
| Secrets/KMS | `docs/security/secrets-and-kms.md`, ADR 0033, `EnvelopeEncryptionTests`, `VaultTransitWrappingKeyProviderTests` |
| Audit | ADR 0003, `AuditLogTests` |
| Retention/legal hold | `docs/security/retention-and-legal-hold.md`, ADR 0034, `RetentionServiceTests` |
| Sandbox/egress | ADR 0021/0022, `DockerSandboxRunnerTests`, `EgressProxyServerTests` |
| Reporting/integrations | ADR 0037-0041, reporting/export/SIEM/webhook tests |
| HA/deployment | ADR 0036, `HelmChartTests`, `deploy/helm/trex/verify.sh` |
| SLO/load | `docs/slo.md`, `docs/operations/load-and-soak-results.md` |
| Release supply chain | ADR 0042, `docs/release-engineering/release-process.md`, `ReleaseArtifactTests`, release workflow |
| Incident response | `docs/operations/incident-response.md` |
| CI evidence | `.github/workflows/ci.yml`, CodeQL, dependency review, CycloneDX SBOM, container scan |

## 6. Known gaps and remediation plan

| Gap | Risk | Owner | Planned action |
| --- | --- | --- | --- |
| No independent platform assessment | High | Human owner / security | Commission #47; fix/accept findings; retest critical/high. |
| Compliance mapping not reviewed by security/legal | High | Compliance/legal | Review this draft, confirm applicability, approve or reject claims; record sign-off. |
| Data-classification schedule and legal basis not approved | High | Legal/privacy | Approve classification, retention, and customer responsibilities (#48). |
| Backup/restore and DR not drilled on representative infrastructure | Medium | Platform/security | Run documented restore drill; record RPO/RTO and evidence. |
| RLS opt-in only | Medium | Platform/security | Document deployment requirement; validate RLS in staging; consider default-on. |
| Release signing pipeline not exercised with GitHub OIDC/registry | Medium | DevOps/security | Execute a dry run and a human-approved release; verify cosign/provenance. |
| Kubernetes install/upgrade not executed on a real cluster | Medium | Platform | Validate Helm install/upgrade/rollback on supported cluster and managed PostgreSQL. |
| Incident contacts/legal disclosure timelines not set | Medium | Security/legal | Fill private roster; run tabletop; record ownership. |
| No formal crypto review | Medium | Security | Independent review of AES-GCM/ES256/HMAC/key lifecycle and provider contract. |
| ASVS version and control applicability not confirmed | Medium | Security | Human reviewer updates to current ASVS and records exclusions. |
| People/physical controls not evidenced | Medium | Customer/compliance | Document customer responsibility and evidence expectations. |

## 7. Review and maintenance

- **Proposed maintenance owner:** human owner (`uranium89`) until a named security/compliance
  owner is appointed; engineering maintains the linked evidence.
- **Cadence:** quarterly, and on any change to identity, tenancy, audit, evidence, crypto,
  release, or deployment controls.
- **Change control:** update this mapping in the same PR as the control change; do not remove
  evidence links without a replacement.
- **Claim discipline:** do not state or imply SOC 2, ISO 27001, or ASVS certification. Use
  "supports", "mapped", and "evidence available" only after human review.

## 8. Human sign-off (required)

| Review | Reviewer | Date | Decision | Notes |
| --- | --- | --- | --- | --- |
| Security/engineering review | Not obtained | 2026-12-12 | Accepted as residual risk | Time-bound [GA risk acceptance](../security/risk-acceptance-2026-12.md); review still required by 2027-03-12 (#113) |
| Compliance/legal review | Not obtained | 2026-12-12 | Accepted as residual risk | No certification claim; review still required by 2027-03-12 (#113) |
| Maintenance owner appointment | `uranium89` (interim) | 2026-12-12 | Interim owner | Quarterly cadence; named compliance owner still required (#113) |

This remains an internal draft, not a certification. The human owner accepted the residual
risk of proceeding without review until 2027-03-12; see
[`risk-acceptance-2026-12.md`](../security/risk-acceptance-2026-12.md).
