# Security policy

TREX is defensive-assurance software for authorized security assessments. The security
of the platform itself — tenant isolation, authorization, scope enforcement, evidence
handling, and secret management — is core to the product, and we appreciate responsible
disclosure.

## Supported versions

Only the latest `main` branch and the most recent tagged release (when published) are
supported with security fixes. There is no support window for older releases; upgrade
before reporting issues against them.

## Reporting a vulnerability

**Do not open a public GitHub issue for a security vulnerability.**

Report privately through GitHub Security Advisories:

1. Go to the repository's **Security** tab.
2. Choose **Advisories → Report a vulnerability**.
3. Describe the issue, affected component/version, impact, and a minimal reproduction
   against a local instance.

If GitHub private reporting is unavailable to you, open a **Private security contact
request** issue (see the issue chooser) that contains only a request for a private
channel. Do not include vulnerability details, reproduction steps, or target data in
that public issue; the maintainers will reply with a private channel.

Please do not include real credentials, tokens, or third-party target data in reports.
Redact anything you do not own.

## Scope and safe harbor

- Test **only against your own local instance** of TREX. Never scan, probe, or exploit
  public or third-party targets as part of a security report.
- In-scope areas include tenant isolation and authentication/authorization bypasses,
  scope/RoE enforcement flaws, approval-policy bypasses, secret or evidence leakage,
  unsafe deserialization/RCE in the API or sandbox runner, and supply-chain integrity
  issues in the release pipeline.
- Out of scope: findings that merely restate documented operator responsibilities
  (e.g. "enabling the development header fallback on an exposed network is unsafe" —
  see [docs/ui.md](docs/ui.md)), denial of service against public instances you do not
  own, and social engineering of maintainers or users.

We will acknowledge reports, investigate against a local fixture, and coordinate a fix
and disclosure timeline with you. Please give us reasonable time to ship a fix before
public disclosure.

## Related security documentation

- [docs/security/README.md](docs/security/README.md) — security documentation index.
- [docs/security/threat-model-v0.md](docs/security/threat-model-v0.md) — v0 threat model.
- [docs/operations/incident-response.md](docs/operations/incident-response.md) — incident
  response and disclosure runbook.
- [.github/copilot-instructions.md](.github/copilot-instructions.md) — the
  non-negotiable safety invariants every change must preserve.
