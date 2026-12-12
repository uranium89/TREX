# Threat-model v0 decision tracker

Tracker for the decisions listed in issue #62 and section 10 of
[`threat-model-v0.md`](threat-model-v0.md). The human gates are dispositioned by the
time-bound [GA risk acceptance](risk-acceptance-2026-12.md); they are not claimed as completed
reviews. A decision is resolved when its ADR or
implementation record exists, its verification evidence is linked, and its residual risks are
explicit. The GA gate still requires the human sign-off in section 12 of the threat model; a
technical decision being resolved does not by itself enable real target, model, sandbox, or
multi-tenant traffic.

Status values: **Resolved** (ADR/implementation and verification exist), **Resolved with
deployment condition** (code is complete but a deployment/contract/legal action remains), and
**Human gate** (requires an external reviewer or approval).

| # | Decision | ADR / record | Implementation | Owner | Verification evidence | Status / residual risk |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Egress proxy architecture, DNS resolution, fail-closed behavior | [ADR 0022](../adr/0022-egress-allowlist-proxy.md) | #29 | Security/architecture | `EgressProxyServerTests`; fail-closed, redirect, DNS-pinning and private-address denial cases | **Resolved.** Direct egress is denied by deployment network policy; the proxy is mandatory in the sandbox composition. |
| 2 | Sandbox isolation technology and host hardening | [ADR 0021](../adr/0021-sandbox-runner.md) | #28 | Security/platform | `SandboxRunnerTests`; digest-pinned images, internal network, no host mounts, resource limits | **Resolved with deployment condition.** Host kernel/runtime hardening and seccomp profiles remain the operator's deployment responsibility. |
| 3 | Tenant isolation model and deployment model | [ADR 0032](../adr/0032-tenant-isolation.md) | #38 | Architecture/security | `TenantIsolationTests`; EF tenant filters plus cross-tenant denial tests | **Resolved with deployment condition.** PostgreSQL RLS is an opt-in deployment script, not the default; default deployment relies on EF filters and tenant-scoped keys. |
| 4 | Evidence integrity, signing, chain of custody, WORM/retention | [ADR 0025](../adr/0025-content-addressed-encrypted-evidence.md), [ADR 0029](../adr/0029-signed-evidence-bundles.md), [ADR 0034](../adr/0034-retention-legal-hold.md) | #32, #36, #41 | Governance/security | `EvidenceCaptureServiceTests`, `EvidenceBundleTests`, retention/legal-hold tests; tamper and quote-mismatch rejection | **Resolved with deployment condition.** WORM object storage and retention enforcement are deployment/provider responsibilities; the application provides hashes, encryption, append-only audit, and signed bundles. |
| 5 | Secrets management, KMS, key rotation, tenant key scope | [ADR 0033](../adr/0033-secrets-envelope-encryption.md) | #39 | Security/platform | Secret-store and envelope-encryption tests; fail-closed missing-key tests | **Resolved with deployment condition.** Local KEK is for development; production must use the documented secret store/Vault Transit path and rotate keys. |
| 6 | LLM provider data handling, retention/training, gateway logging | [ADR 0011](../adr/0011-model-agnostic-llm-gateway.md) | #20 | Security/AI platform | LLM gateway/mock tests, redaction tests; live-provider smoke is opt-in and skipped without credentials | **Resolved with deployment condition.** Provider contract, retention/training settings, and regional data handling are procurement/deployment actions. No real provider is contacted by CI. |
| 7 | Audit storage, immutability, access, retention | [ADR 0003](../adr/0003-tamper-evident-audit.md) | #19 | Governance/platform | `AuditLogTests`; append-only trigger, hash-chain verification, concurrent-write and global-stop chaining tests | **Resolved.** Audit retention remains governed by ADR 0034; audit reads are tenant-scoped. |
| 8 | Kill-switch authority, approval workflow, break-glass | [ADR 0008](../adr/0008-kill-switch-and-time-windows.md) | #17, #18 | Governance/product | `KillSwitchServiceTests`; load-run stop propagation/recovery; budget cap under concurrency | **Resolved with process condition.** Human-only stop/clear is enforced. A formal break-glass authorization and on-call escalation procedure is part of the incident-response runbook and needs human ownership. |
| 9 | Release signing/provenance and deploy-time verification | [ADR 0042](../adr/0042-release-signing-provenance.md) | #50 | DevOps/security | `ReleaseArtifactTests`; `.github/workflows/release.yml`; local clean-install/upgrade/rollback verification; Trivy clean scan | **Resolved with human gate.** The pipeline is implemented, but publishing a tag/release requires explicit human approval and repository GHCR/OIDC permissions. |
| 10 | PII/data classification and retention schedule | [ADR 0028](../adr/0028-evidence-minimization-and-access.md), [ADR 0034](../adr/0034-retention-legal-hold.md), [risk acceptance](risk-acceptance-2026-12.md) | #35, #41 | Governance/legal | Redaction/minimization and retention/legal-hold tests; evidence access controls | **Accepted residual risk until 2027-03-12.** Technical controls exist; formal legal/compliance review remains required (#48, #113). |
| 11 | Incident response and disclosure process | [Incident response runbook](../operations/incident-response.md), [risk acceptance](risk-acceptance-2026-12.md) | #62 | Security/legal | Runbook review, tabletop exercise, contact-roster ownership | **Accepted residual risk until 2027-03-12.** Runbook is drafted; named contacts, legal disclosure timelines, and a tabletop exercise remain post-GA actions (#113). |
| 12 | Supported deployment platforms and network policy | [ADR 0036](../adr/0036-ha-helm-leadership.md), [ADR 0044](../adr/0044-docker-compose-deployment.md) | #40, #116 | Platform | `HelmChartTests`, `deploy/helm/trex/verify.sh`, `DockerComposeDeploymentTests`, Compose smoke test | **Resolved with deployment condition.** Helm lint/template and Compose install/restart/persistence are verified. Single-host Compose is not HA; a real Kubernetes cluster install and managed-PostgreSQL behavior remain staging validation. |

## High-risk approval gate

The threat model requires two human reviewers for safety-critical implementation changes before
the related capability is enabled for real traffic. No real target traffic, model access,
sandbox execution against third-party systems, multi-tenant production use, or public evidence
export is enabled by this tracker.

| Gate | Required reviewers | Status |
| --- | --- | --- |
| Security reviewer (implementation gate) | Named security reviewer | **Accepted as residual risk** until 2027-03-12; not reviewed. See [risk acceptance](risk-acceptance-2026-12.md). |
| Engineering/governance reviewer (implementation gate) | Named engineering/governance reviewer | **Accepted as residual risk** until 2027-03-12; not reviewed. See [risk acceptance](risk-acceptance-2026-12.md). |
| Independent platform assessment | External assessor | **Accepted as residual risk** until 2027-03-12; internal pre-assessment at [internal-assessment-2026-12.md](internal-assessment-2026-12.md) does not satisfy it. Tracked in #113. |
| Compliance mapping review | Security/compliance/legal | **Accepted as residual risk** until 2027-03-12; draft mapping not reviewed. Tracked in #113. |

## Maintenance

- Owner: repository security owner (currently the human owner in the threat model); the GA
  exception expires 2027-03-12 and is tracked in #113.
- Update this tracker whenever an ADR is added/superseded, a verification test is removed, or
  a deployment condition changes.
- Close #62 only when the human gates above are recorded as approved or explicitly accepted
  as residual risk with an owner and expiry.
