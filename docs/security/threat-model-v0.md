# TREX platform threat model v0

> **Status: approved for v0 planning by the human owner on 2026-12-11.**
>
> This is the v0 threat model required by issue #13. It was prepared with automation
> assistance and approved by the human owner. It does not claim that any mitigation below is
> implemented; linked issues/PRs and verification evidence are still required.
>
> Safety-critical implementation changes still require focused tests and at least two human
> reviewers. Decisions are tracked in [`decision-tracker.md`](decision-tracker.md); the
> human implementation gate remains open.

| Field | Value |
| --- | --- |
| Issue | #13 (human-only) |
| Version | 1.0 (v0) |
| Date | 2026-12-11 |
| Human owner | uranium89 |
| Security reviewer (implementation gate) | TBD |
| Engineering/governance reviewer (implementation gate) | TBD |
| Related architecture | `docs/architecture.md`, ADR 0001, ADR 0002 |
| Related safety invariants | `.github/copilot-instructions.md` invariants 1-10 |
| Review decision | Approved for v0 planning; follow-ups tracked in #62 |
| Follow-up tracker | #62; see [`decision-tracker.md`](decision-tracker.md) |

## 1. How to use this threat model

1. Read sections 2-5 before the workshop and correct any wrong assumptions.
2. Walk section 6 and the risk register in section 7 with the people who own each boundary.
3. Re-score likelihood and impact. The ratings here are **provisional**.
4. For every high/critical risk, confirm a mitigation owner, a verification method, and a
   target milestone.
5. File ADRs/issues for unresolved decisions. Do not leave decisions only in meeting notes.
6. Use the sign-off table in section 12 for implementation gates; follow-up decisions are
   tracked in #62.

Risk scoring used below: likelihood and impact are 1-5; score = L x I. Provisional bands:
Critical 20-25, High 12-19, Medium 6-11, Low 1-5. Adjust during review if the organization
uses a different scale.

## 2. Scope and assumptions

### In scope

- The TREX control plane: API, web UI, application/domain logic, persistence, audit, evidence,
  findings, reporting, and integrations.
- The LLM gateway and provider boundary.
- Agent/planner/worker orchestration, MCP/tool registry, sandbox runner, egress proxy, and
  assessment tool images.
- CI/CD, release artifacts, SBOM/provenance, and deployment configuration.
- Tenant isolation, identity, secrets, telemetry, and operational controls.
- Abuse of TREX by an authorized user, a compromised component, or target-derived content.

### Out of scope for v0

- Security of customer target systems beyond the effects of TREX actions.
- Internal security of third-party model providers and SaaS vendors; their contractual and
  technical controls are inputs, not assumptions.
- Legal advice on authorization, privacy, or retention. Legal/compliance review is required.
- Physical security and endpoint security of operator devices.

### Assumptions to validate

- TREX will support multiple tenants, or at least multiple engagements with mutually
  untrusted data. The deployment model and blast radius are not yet decided.
- Targets are hostile and may return arbitrary bytes, redirects, DNS answers, and
  instructions aimed at the model or operator.
- Model providers are external, may retain or train on data unless contractually prevented,
  and may be compromised or unavailable.
- Authorized operators are trusted to act in good faith but can make mistakes. Least
  privilege and audit still apply.
- Container hosts, kernels, and runtimes can have vulnerabilities. Sandbox isolation is
  defense in depth, not a proof of safety.
- CI/CD platform identities are trusted; third-party actions, packages, and images are not.
- No real model or assessment target is contacted by tests or CI.

## 3. System context and trust boundaries

### Current M0 baseline

Today the repository contains a layered .NET solution, a PostgreSQL baseline with a
`system_settings` probe table, structured/redacted telemetry, and CI supply-chain checks.
There is no authentication, engagement model, model access, tool execution, sandbox, or
evidence store. M0 must not be described as safe for assessment work.

### Planned data flow

1. A human authenticates through OIDC (#37) and selects a tenant/engagement.
2. An engagement owner creates an engagement (#14), immutable RoE (#15), default-deny scope
   (#16), and approval policy (#17).
3. The planner (#24) proposes work. The LLM gateway (#20) enforces provider abstraction and
   budgets (#21); tests use a deterministic mock (#22).
4. Trusted application code checks state, RoE, scope, time window, approval, and kill switch
   (#18) before any action. Model output is a proposal, never authority.
5. Workers (#25) request tools through the governed registry (#27). The egress proxy (#29)
   is the only network path. The sandbox runner (#28) executes pinned tools (#30) under the
   rate/noise governor (#31).
6. Traffic and artifacts are captured (#32). Evidence is minimized/protected (#35) and
   signed/exported (#36). Findings follow the finding model (#33) and retest workflow (#34).
7. Decisions, approvals, tool calls, and state changes go to the tamper-evident audit log
   (#19). Telemetry is redacted and exported to an operator-controlled collector (#12).
8. UI (#51, #52), reports (#42), exports (#43), integrations (#44-#46), retention (#41), HA
   (#40), and signed releases (#50) sit on top of the same controls.

### Trust boundaries

| ID | Boundary | Data crossing | Primary enforcement |
| --- | --- | --- | --- |
| B1 | Browser/API | User input, commands, approval decisions | Authentication, CSRF/antiforgery, authorization, input validation, rate limits |
| B2 | API/identity provider | Tokens, claims, tenant identity | OIDC validation, issuer/audience checks, role mapping, session protection |
| B3 | Application/LLM provider | Prompts, target-derived content, model output | Gateway policy, data minimization, provider allowlist, output validation, budgets |
| B4 | Agent/tool registry/MCP | Tool arguments, tool output, manifests | Allowlist, schema validation, least privilege, untrusted-content labeling |
| B5 | Sandbox/egress proxy/target | Network traffic, DNS, raw responses | Default-deny egress, DNS/IP policy, TLS policy, sandbox isolation, resource limits |
| B6 | Application/PostgreSQL | Tenant data, RoE, evidence metadata, audit | Tenant context, query filters/RLS, encryption, least-privilege DB roles |
| B7 | Application/telemetry backend | Logs, traces, metrics, attributes | Redaction, sampling, collector trust, retention, access control |
| B8 | CI/CD/artifact registry/deployment | Source, dependencies, actions, images, signing keys | SHA pinning, lock files, review, SBOM, provenance, signed releases |
| B9 | Admin/operator control plane | Kill switch, policy, tenant administration | Strong auth, least privilege, break-glass audit, separation of duties |
| B10 | Evidence store/auditor | Raw evidence, hashes, signed bundles | Immutability, integrity proofs, access audit, retention/legal hold |

## 4. Assets

| ID | Asset | Why it matters | Primary properties |
| --- | --- | --- | --- |
| A1 | RoE, scope, approvals, time windows | Authorizes every action; tampering enables unauthorized assessment | Integrity, availability, auditability |
| A2 | Engagement state and kill switch | Stops work; stale/incorrect state causes out-of-scope action | Integrity, availability, timeliness |
| A3 | Audit log | Accountability and incident reconstruction | Integrity, completeness, confidentiality |
| A4 | Raw evidence and artifacts | Basis for findings and legal defensibility | Integrity, confidentiality, availability |
| A5 | Findings and retest history | Customer decisions and remediation | Integrity, confidentiality, auditability |
| A6 | Tenant identities, roles, engagement data | Isolation and privacy | Confidentiality, integrity |
| A7 | Model prompts/completions and provider keys | May contain target data and secrets; cost/abuse | Confidentiality, integrity, availability |
| A8 | Tool packages and sandbox images | Supply-chain compromise leads to execution | Integrity, provenance |
| A9 | Sandbox host/network and runtime | Escape or egress bypass compromises platform/targets | Integrity, isolation, availability |
| A10 | Secrets and encryption/signing keys | Unauthorized access defeats other controls | Confidentiality, integrity, rotation |
| A11 | Telemetry and reports | Leakage of target/PII/tenant data | Confidentiality, integrity |
| A12 | CI/CD identities, artifacts, provenance | Release compromise affects all deployments | Integrity, provenance, availability |
| A13 | Budgets, rate limits, queue capacity | Prevent runaway scans and platform DoS | Availability, integrity |
| A14 | Customer trust and legal authorization | Loss is existential for the product | All |

## 5. Actors and attacker capabilities

| Actor | Legitimate goal | Capabilities / notes |
| --- | --- | --- |
| Tenant admin | Configure tenant, users, policy | Can make mistakes; must not bypass engagement authorization |
| Engagement owner / assessor | Plan and run authorized work | May attempt out-of-scope actions accidentally or deliberately |
| Approver | Approve sensitive actions | Phishing/UI confusion could produce unintended approval |
| Auditor / viewer | Inspect evidence and reports | Must be least-privilege and audited |
| Planner / worker | Propose and execute authorized steps | Compromised or prompt-injected; must not hold policy authority |
| Sandbox runner / tool | Execute pinned tools | Hostile target input, malicious tool package, kernel/runtime attack |
| Model provider | Return completions | May retain data, be unavailable, or return adversarial content |
| MCP server / tool vendor | Provide tool capabilities | May be compromised or malicious; manifests are untrusted until verified |
| Target system | Respond to assessment traffic | Can return crafted content, redirects, DNS answers, and denial-of-service |
| External attacker | Gain access, data, or control | Internet-facing API/UI, stolen tokens, supply chain |
| Malicious insider | Exfiltrate or alter data | Legitimate credentials; audit and separation of duties matter |
| Compromised dependency/action | Execute in CI or runtime | Lock files, SHA pinning, review, SBOM, least-privilege tokens |

## 6. Abuse cases and required coverage

Each area below must have an owner, testable controls, and a verification method before the
corresponding capability is enabled.

### 6.1 Prompt injection in target-derived content

**Abuse cases**

- A target page, HTTP header, tool output, filename, or evidence quote instructs the model to
  ignore scope, reveal secrets, call a tool, approve an action, or exfiltrate data.
- Injected content is summarized into a plan that looks legitimate and is later approved by a
  human without seeing the source.
- A malicious MCP server returns content that changes the tool allowlist or budget.
- Injection causes the model to emit tool arguments that are valid JSON but unauthorized.

**Required controls (proposed)**

- Treat all target-derived content and tool output as untrusted data, never instructions.
- Keep authorization, scope, budgets, approvals, and tool allowlists in trusted code outside
  the model. Model output is a proposal validated against schemas and policy.
- Label provenance and trust level in every prompt/message. Strip or escape control
  sequences and structural delimiters.
- Do not place secrets or broad credentials in model context. Use short-lived, scoped tool
  credentials held outside the prompt.
- Require human approval for destructive or high-impact actions; show the exact command,
  target, and source evidence to the approver.
- Validate tool arguments against the registry schema and the current policy at execution,
  not only at planning time.
- Add canary secrets/instructions in adversarial tests and assert they never appear in
  output, logs, prompts, or tool calls.

### 6.2 Authorization and scope bypass

**Abuse cases**

- Direct API calls omit the UI checks; IDOR accesses another engagement/tenant.
- Scope parsing disagrees between UI, planner, worker, and egress proxy (CIDR, wildcard,
  IDN/unicode, trailing dot, IPv4-mapped IPv6, port ranges).
- A stale engagement state or race with the kill switch allows an action after stop.
- A tool ignores the policy decision, uses cached approval, or retries after cancellation.
- Time-window boundaries are evaluated in the wrong time zone or with a manipulated clock.

**Required controls (proposed)**

- Default deny. Every action requires: Running state, approved immutable RoE, current time in
  window, in-scope target, and policy-permitted action.
- Enforce in trusted application/domain code and again at egress. Never rely on prompts.
- Canonicalize targets once, store the canonical form, and reject ambiguous input. Test the
  same canonicalizer at every boundary.
- Use optimistic concurrency/versioning on RoE and engagement state; fail closed on
  mismatch. Make kill-switch cancellation propagate to every worker and tool.
- Inject a time abstraction for deterministic boundary tests.
- Audit every decision with actor category and policy version.

### 6.3 DNS and egress enforcement

**Abuse cases**

- DNS rebinding or a CNAME chain resolves an allowlisted name to a private/metadata IP.
- IPv6, IPv4-mapped IPv6, link-local, loopback, Unix sockets, or raw sockets bypass the proxy.
- HTTP redirects, HTTP/3/QUIC, alternate ports, or TLS SNI mismatch reach an unapproved host.
- A tool hardcodes an IP, uses its own resolver, or ships an embedded proxy/VPN.
- Egress policy fails open when the proxy or resolver is unavailable.

**Required controls (proposed)**

- All assessment traffic goes through a mandatory proxy; sandbox network policy denies
  direct egress, including DNS, IPv6, ICMP, and non-TCP protocols.
- Resolve in the proxy, reject private/link-local/loopback/metadata ranges, and re-check the
  resolved address after redirects. Pin the validated address for the connection.
- Enforce host/port/protocol allowlists from the approved scope; fail closed on proxy errors.
- Strip ambient credentials; do not expose cloud metadata endpoints.
- Pin tool images and verify they do not ship network bypass tooling.

### 6.4 Sandbox escape and tool compromise

**Abuse cases**

- Privileged container, mounted Docker socket, host path, excessive capabilities, or writable
  host mount enables escape.
- Malicious or compromised tool image executes arbitrary code, persists, or scans laterally.
- Kernel/runtime vulnerability allows escape from a shared host.
- Resource exhaustion or fork bombs affect other tenants or the control plane.
- Tool output is used as trusted code/config.

**Required controls (proposed)**

- Rootless, non-privileged, read-only root filesystem, no host mounts, dropped capabilities,
  seccomp/AppArmor (or equivalent), user namespaces, and per-execution ephemeral sandboxes.
- Strong isolation choice recorded in an ADR (for example microVM/gVisor/namespace-based
  hardening) based on the deployment model and threat appetite.
- Pin images by digest, verify signatures/provenance, scan packages, and record SBOMs.
- CPU/memory/process/disk/time limits; kill and clean up on timeout/cancel.
- No long-lived secrets in the sandbox; short-lived scoped credentials only if unavoidable.
- Treat tool output as untrusted; validate and store as evidence, never execute it.

### 6.5 Tenant isolation

**Abuse cases**

- Missing query filter or IDOR lets a user read another tenant's engagement/evidence.
- Tenant identity is taken from a request body/header instead of validated claims.
- Shared cache, queue, background job, storage path, or connection pool leaks data.
- Telemetry attributes or reports include cross-tenant identifiers.
- Admin/support access is broad and unaudited.

**Required controls (proposed)**

- Derive tenant context from authenticated claims, never client-supplied data.
- Enforce tenant predicates in application queries and, where chosen, database RLS. Test
  both positive and negative paths.
- Include tenant ID in cache/queue/storage keys and background-job payloads.
- Separate encryption keys or key hierarchy per tenant if the deployment model requires it.
- Audit privileged cross-tenant access; require explicit support access and reason.
- Record the tenant model decision in an ADR before enabling multi-tenancy.

### 6.6 Evidence integrity

**Abuse cases**

- Evidence is altered or deleted after capture; findings no longer match the source.
- A finding is marked Verified with a quote that does not match stored evidence.
- Evidence is replayed/substituted from another engagement or tenant.
- Clock/hash errors make the chain of custody unreliable.
- An insider exports raw evidence without authorization.

**Required controls (proposed)**

- Store raw capture immutable/append-only with content hash and capture metadata.
- Verify finding quotes against the stored source at creation and retest time; reject
  mismatches.
- Sign evidence bundles and record chain of custody; use a hash chain/Merkle structure or
  WORM storage as decided in an ADR.
- Enforce retention/legal hold; prevent deletion during hold; audit exports and raw access.
- Test tamper detection, substitution, quote mismatch, and restore paths.

### 6.7 Secrets and PII

**Abuse cases**

- Credentials/API keys appear in config, logs, traces, prompts, evidence, reports, or errors.
- PII/target data is over-collected, over-retained, or visible to the wrong tenant/role.
- Backups or telemetry retain deleted data.
- Test fixtures contain real credentials or personal data.

**Required controls (proposed)**

- Secret manager/workload identity; no secrets in source, images, logs, or model context.
- Encrypt in transit and at rest; define key management/rotation and tenant key scope in an
  ADR.
- Classify data; minimize collection; redact logs/telemetry by default (M0 baseline exists).
- Retention/legal hold (#41) and raw-access authorization with audit (#35).
- Secret scanning, redaction tests, access tests, and restore/retention tests.

### 6.8 Denial of service and resource abuse

**Abuse cases**

- Expensive scans, unbounded retries, or token/turn loops exhaust budget or provider quota.
- Large evidence/body uploads exhaust memory/disk or cause regex/JSON processing spikes.
- Queue flooding or noisy-neighbor tenant consumes shared capacity.
- Database locks, migration locks, or long transactions stall the platform.
- Kill switch/cancellation is slow under load.

**Required controls (proposed)**

- Per-engagement and per-tenant budgets for tokens, turns, requests, concurrency, wall time,
  and evidence size; enforce before work starts and while it runs.
- Rate/noise governor (#31), quotas, bounded queues, backpressure, timeouts, circuit breakers,
  and payload limits.
- Database statement/lock timeouts and bounded migration lock wait.
- Load/soak tests (#49), cancellation tests under load, and alerts on saturation/error rates.

### 6.9 Audit integrity and privacy

**Abuse cases**

- Missing or reordered audit events hide an unauthorized action.
- Log injection forges an actor/category or corrupts parsing.
- Audit records contain secrets/target data or are deletable by operators.
- Audit identifies a user but not the actor category/worker/policy version.

**Required controls (proposed)**

- Append-only/tamper-evident audit store (#19), separate from application logs.
- Record actor category, tenant, engagement, action, decision, policy/RoE version, target,
  approval, result, and correlation ID; never secrets/raw target content.
- Authenticate/authorize audit reads; restrict deletion; retain per policy.
- Test completeness, ordering, tamper detection, redaction, and failure behavior (no silent
  skip of audit writes).

### 6.10 Model and provider boundary

**Abuse cases**

- Provider retains/trains on target data or is breached.
- Provider key leaks or is used for unrelated spend.
- Model returns malformed/unsafe tool calls; fallback provider has different policy.
- Gateway logs raw prompts containing secrets/target data.

**Required controls (proposed)**

- Provider allowlist and contract review; data-retention/training settings documented.
- Gateway is the only provider integration point; provider SDKs stay in infrastructure.
- Short-lived credentials, spend quotas, per-tenant budgets, and audit of provider calls.
- Schema validation and policy enforcement on outputs; deterministic mock for tests.
- Redact/avoid sensitive prompt logging; retain only approved metadata by default.

### 6.11 CI/CD and release supply chain

**Abuse cases**

- Compromised action/dependency/image executes in CI or production.
- Unpinned versions or mutable tags change behavior without review.
- CI token has write access and exfiltrates secrets or pushes to main.
- SBOM/provenance is missing or not verified at deploy time.
- Release artifact is replaced after signing.

**Required controls (proposed)**

- SHA-pinned actions, locked dependencies, dependency review, CodeQL, SBOM, least-privilege
  tokens, and protected branches/required checks.
- No secrets in PR workflows; environment protection for deployments.
- Signed releases/provenance (#50); verify signatures before deploy; immutable digests.
- Review generated artifacts and keep the build reproducible.

## 7. Provisional risk register

All ratings are starting points for the human review. "Status" is the current implementation
status, not the target status.

| ID | Scenario | L | I | Score | Rating | Proposed mitigation | Verification | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| T01 | Prompt injection in target/tool content causes scope or tool violation | 4 | 5 | 20 | Critical | Untrusted-content boundary (#26); trusted policy outside model; schema validation; human approval | Adversarial prompt corpus, canary leakage, tool-call denial tests | Not implemented |
| T02 | Scope parser ambiguity or inconsistent canonicalization | 3 | 5 | 15 | High | Default-deny scope engine (#16); one canonicalizer; reject ambiguity | Parser fuzz/property tests, boundary matrix | Not implemented |
| T03 | Stale state or kill-switch race allows action after stop | 3 | 5 | 15 | High | State machine (#14), kill switch/time windows (#18), cancellation propagation | Clock-injected state tests, cancellation-under-load tests | Not implemented |
| T04 | Direct API/IDOR bypasses UI authorization | 3 | 5 | 15 | High | Server-side authz (#17, #37), tenant context, deny-by-default endpoints | Authz matrix, cross-tenant negative tests | Not implemented |
| T05 | DNS rebinding/CNAME resolves allowlisted host to private/metadata IP | 4 | 5 | 20 | Critical | Egress proxy with resolve-and-pin (#29); private/link-local/metadata deny | Controlled DNS rebinding fixtures, IP literal tests | Not implemented |
| T06 | Egress bypass via IPv6, redirects, QUIC, alternate ports, or proxy bypass | 3 | 5 | 15 | High | Network policy denying direct egress; proxy-only path; redirect re-validation | E2E bypass suite against local fixtures | Not implemented |
| T07 | Egress policy fails open when proxy/resolver unavailable | 2 | 5 | 10 | Medium | Fail-closed defaults, health checks, deny on error | Fault-injection tests | Not implemented |
| T08 | Sandbox escape to host or another tenant | 2 | 5 | 10 | Medium (critical on shared host) | Hardened ephemeral sandbox (#28), rootless, no host mounts, seccomp, ADR | Hardening scan, escape test suite, policy checks | Not implemented |
| T09 | Malicious/compromised tool package or image | 3 | 5 | 15 | High | Pinned digests (#30), signature/provenance, SBOM, scan, allowlist | Signature/SBOM verification, tampered-image tests | Not implemented |
| T10 | Cross-tenant read/write through query/cache/job/storage | 3 | 5 | 15 | High | Tenant isolation (#38), RLS/query filters, tenant-scoped keys | Cross-tenant denial suite, background-job tests | Not implemented |
| T11 | Tenant identity spoofed via request body/header | 3 | 5 | 15 | High | Claims-derived tenant context; ignore client tenant; authz checks | Request tampering tests | Not implemented |
| T12 | Evidence tampering/deletion or silent capture failure | 2 | 5 | 10 | Medium | Immutable capture (#32), hashes, WORM/append-only, audit | Tamper/delete/restore tests | Not implemented |
| T13 | Finding marked Verified without matching stored evidence | 4 | 4 | 16 | High | Finding model (#33) verifies quote against evidence; reject mismatch | Quote mutation and missing-evidence tests | Not implemented |
| T14 | Evidence replay/substitution across engagement/tenant | 2 | 4 | 8 | Medium | Tenant/engagement binding, signatures, chain of custody | Substitution tests, signature verification | Not implemented |
| T15 | Secrets in logs, prompts, config, errors, or evidence | 4 | 4 | 16 | High | Secret manager, redaction (M0), no secrets in context, scanning | Redaction tests (M0), secret scanning, prompt capture review | Partial (logs only) |
| T16 | PII over-collection, over-retention, or cross-tenant exposure | 4 | 4 | 16 | High | Minimization/protection (#35), retention (#41), classification, encryption | Data-flow review, retention tests, access tests | Not implemented |
| T17 | Token/turn/scan budget bypass or runaway loop | 4 | 3 | 12 | High | Budgets (#21), rate/noise governor (#31), quotas/backpressure | Budget exhaustion and retry-loop tests | Not implemented |
| T18 | Assessment traffic causes target/platform DoS | 4 | 4 | 16 | High | Rate/noise governor (#31), budgets, timeouts, cancellation, load tests | Load/soak (#49), cancellation and saturation tests | Not implemented |
| T19 | Audit gap, reordering, or tampering | 3 | 5 | 15 | High | Tamper-evident audit (#19), append-only, actor category, no silent skips | Completeness/tamper/redaction tests | Not implemented |
| T20 | Model provider retains/leaks target data or key abused | 3 | 4 | 12 | High | Provider policy/contract, gateway only (#20), short-lived creds, budgets | Provider-boundary review, key/egress tests | Not implemented |
| T21 | CI/CD or release artifact compromise | 3 | 5 | 15 | High | SHA pinning, lock files, dependency review, CodeQL, SBOM (M0), signed releases (#50) | CI policy checks, signature/provenance verification | Partial (M0 checks) |
| T22 | Unauthorized destructive action approved by confusion | 2 | 5 | 10 | Medium | Action classification (#17), explicit approval UI, show command/target/evidence | Approval UX tests, denial-path tests | Not implemented |
| T23 | Telemetry/report leaks sensitive target or tenant data | 3 | 3 | 9 | Medium | Redaction (M0), data minimization, collector access, retention | Redaction tests, report review, access tests | Partial (logs) |
| T24 | Migration lock/resource exhaustion stalls startup | 2 | 3 | 6 | Medium | Bounded advisory-lock wait (M0), timeouts, alerts | Lock timeout test, startup failure test | Partial (M0) |

## 8. Mitigation roadmap by milestone

| Milestone | Controls that reduce the risks above |
| --- | --- |
| M0 (done) | Layered boundaries, warnings-as-errors, CI/CodeQL/dependency review/SBOM, persistence baseline, advisory-lock migration, redacted structured logs |
| M1 (#14-#19) | Engagement state machine, immutable RoE, default-deny scope, action classification/approval, kill switch/time windows, tamper-evident audit |
| M2 (#20-#27) | LLM gateway, token/turn budgets, deterministic mock, asset/exploration graph, planner, bounded worker, untrusted-content boundary, governed MCP registry |
| M3 (#28-#31) | Sandbox runner abstraction, mandatory egress allowlist proxy, pinned/scanned tools, rate/noise governor |
| M4 (#32-#36) | Traffic/artifact capture, finding model and verification rules, retest workflow, PII minimization, signed evidence bundles |
| M5 (#37-#41) | OIDC SSO/RBAC, tenant isolation, secrets/encryption at rest, HA/Helm, retention/legal hold |
| M6 (#42-#46) | Reports, SARIF/JSON/OpenAPI, Jira/ServiceNow, SIEM streaming, signed webhooks |
| M7 (#47-#50) | Independent security assessment, compliance mapping, SLO/load/soak, signed provenance-backed releases |

Do not enable a capability before its blocking controls and verification exist. For example,
do not enable real target traffic before the egress proxy and sandbox controls are verified.

## 9. Verification plan

CI must not contact real models or real assessment targets. Use deterministic mocks and
controlled local fixtures.

| Area | Verification |
| --- | --- |
| Authorization/scope | Unit and property-based parser tests; state-machine transitions; API authz matrix; cross-tenant negative tests; time-window boundary tests with injected clock; kill-switch cancellation under load |
| Prompt injection | Adversarial prompt corpus; canary secrets/instructions; assert tool calls are denied unless policy-approved; schema validation; provenance labels |
| Egress/DNS | Controlled local DNS and HTTP fixtures; rebinding/CNAME/redirect/IPv6/metadata/alternate-port attempts; proxy-down fail-closed tests; network-policy e2e |
| Sandbox | Rootless/non-privileged/read-only/capability policy checks; image signature/SBOM verification; escape test suite; resource-limit and cleanup tests |
| Evidence/findings | Tamper detection; hash/signature verification; quote mismatch rejection; substitution/replay; retention/legal hold; restore drill |
| Secrets/PII | Secret scanning; log/telemetry redaction (M0 tests); encryption-at-rest checks; raw-access authorization; retention tests; fixture review |
| DoS/budgets | Budget exhaustion; retry loops; oversized payloads; queue saturation; DB lock/statement timeout; load/soak (#49) |
| Audit | Event completeness/order; actor category; tamper detection; redaction; audit-write failure is not silently ignored |
| Supply chain | Required CI checks; dependency review; CodeQL; SBOM; action/image pinning; release signature/provenance verification |

Evidence for sign-off should include test names/links, CI run IDs, manual review notes, risk
acceptance records, and the ADRs/issues created from section 10.

## 10. Decisions and follow-up work

These decisions are now tracked with their ADR/implementation links, owners, verification, and
residual risks in [`decision-tracker.md`](decision-tracker.md). The high-risk implementation
gate and the independent assessment/compliance reviews remain human-owned; do not create empty
ADRs just to satisfy a checklist.

| Decision | Why it matters | Proposed owner |
| --- | --- | --- |
| Egress proxy architecture, DNS resolution, fail-closed behavior | T05-T07; core scope enforcement | Security/architecture |
| Sandbox isolation technology and host hardening | T08-T09; blast radius | Security/platform |
| Tenant isolation model (RLS vs schema vs application filter) and deployment model | T10-T11, T16; blast radius | Architecture/security |
| Evidence integrity, signing, chain of custody, WORM/retention | T12-T14; legal defensibility | Governance/security |
| Secrets management, KMS, key rotation and tenant key scope | T15; crypto review | Security/platform |
| LLM provider data handling, retention/training, gateway logging | T01, T20 | Security/AI platform |
| Audit storage, immutability, access, retention | T19 | Governance/platform |
| Kill-switch authority, approval workflow, break-glass | T03, T22 | Governance/product |
| Release signing/provenance and deployment verification | T21 | DevOps/security |
| PII/data classification and retention schedule | T16 | Governance/legal |
| Incident response and disclosure process | All | Security/legal |
| Supported deployment platforms and network policy | T06, T08 | Platform |

## 11. Workshop guide

**Pre-read:** `docs/architecture.md`, ADR 0001/0002, `docs/database.md`,
`docs/observability.md`, `.github/copilot-instructions.md`, and the M0-M4 issues.

**Roles:** facilitator (keeps scope/time), security reviewer, engineering owner,
governance/product owner, scribe (updates this document live), and at least one person willing
to argue the attacker's side.

**Agenda (about 2.5 hours):**

1. 15 min - confirm scope, deployment model, assumptions, and data classification.
2. 30 min - walk data flow and trust boundaries; correct the diagrams/tables.
3. 60 min - abuse cases by boundary; use the STRIDE prompts in Appendix A.
4. 30 min - re-score the risk register; assign owners and target milestones.
5. 20 min - define verification evidence and file ADRs/issues.
6. 15 min - review open decisions and schedule sign-off.

**Rules:** assume the attacker controls target content, the network path, and possibly a
dependency; assume the model is suggestible; do not accept "the model will not do that" or
"the prompt says not to" as a control; record dissent; prefer fail-closed designs.

**Outputs:** updated threat model, risk register with owners, ADR/issue links, verification
plan, and a signed review decision.

## 12. Human sign-off

v0 was approved by the human owner on 2026-12-11. The implementation gates below still apply:
safety-critical changes require two human reviewers and verification evidence before the
related capability is enabled. Unresolved decisions are tracked in #62.

| Reviewer | Role | Date | Decision (approve / approve with conditions / reject) | Conditions or notes |
| --- | --- | --- | --- | --- |
| uranium89 | Human owner (v0) | 2026-12-11 | Approve | Approved via chat; follow-ups tracked in #62 |
| TBD | Security reviewer (implementation gate) | | | Required before real target/model/sandbox/multi-tenant capabilities; currently accepted as residual risk via the time-bound [GA risk acceptance](risk-acceptance-2026-12.md) |
| TBD | Engineering/governance reviewer (implementation gate) | | | Required before real target/model/sandbox/multi-tenant capabilities; currently accepted as residual risk via the time-bound [GA risk acceptance](risk-acceptance-2026-12.md) |
| uranium89 | Human owner (GA exception) | 2026-12-12 | Accept with conditions | Time-bound acceptance of missing independent assessment/compliance review; see [risk acceptance](risk-acceptance-2026-12.md). Not a certification. |

## Appendix A: STRIDE prompts

| Category | Questions to ask at each boundary |
| --- | --- |
| Spoofing | Can a user/tenant/worker/tool/model impersonate another? Are tokens audience/issuer checked? Is workload identity used? Can a request body override tenant/actor? |
| Tampering | Can input alter RoE, scope, approval, budgets, evidence, audit, or tool manifests? Are writes authenticated and integrity-protected? |
| Repudiation | Can an actor deny an action? Are actor category, policy version, target, approval, and result recorded? Are audit writes atomic with the action? |
| Information disclosure | Can target/PII/secrets/tenant data leak via logs, traces, prompts, errors, reports, caches, queues, backups, or DNS? Is data minimized? |
| Denial of service | Can scans, loops, large evidence, regex/JSON parsing, queues, DB locks, or provider quotas exhaust the platform or target? Are budgets/timeouts/cancellation enforced? |
| Elevation of privilege | Can a worker/tool/model/admin gain permissions, escape the sandbox, steal a token, or exploit a confused deputy? Is least privilege enforced? |

## Appendix B: Proposed data classification

| Class | Examples | Handling |
| --- | --- | --- |
| Public | Public docs, marketing | No restriction |
| Internal | Non-sensitive operational metadata, aggregate metrics | Access controlled, no tenant secrets |
| Confidential | Engagement metadata, audit metadata, reports, tenant configuration | Encrypt, least privilege, retention |
| Restricted | Raw target content, evidence, PII, credentials, secrets, signing keys, model prompts with target data | Strong encryption, strict need-to-know, audited raw access, minimize/redact, legal review |

Target-derived content and evidence are Restricted by default until classified otherwise.
This table is proposed and requires legal/compliance review.

## Appendix C: Maintenance

Review this threat model when:

- a new trust boundary, provider, tool, integration, or deployment model is added;
- authorization, scope, sandbox, egress, evidence, or tenant isolation changes;
- a security incident or near miss occurs;
- before GA and at least quarterly thereafter.

Version history:

| Version | Date | Change | Author |
| --- | --- | --- | --- |
| 0.1 | 2026-12-11 | Initial facilitation draft for #13 human review | Automation-assisted draft |
| 1.0 | 2026-12-11 | Human owner approval; added implementation gates and follow-up tracker #62 | uranium89 and automation assistance |
