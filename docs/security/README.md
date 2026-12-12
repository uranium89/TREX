# Security documentation

- [Platform threat model v0](threat-model-v0.md) - approved by the human owner on
  2026-12-11 for v0 planning. It does not claim that mitigations are implemented.
  Safety-critical implementation changes still require two human reviewers.
- [Decision tracker](decision-tracker.md) - ADR/implementation links, owners, verification,
  residual risks, and the open human gates for issue #62.
- [Incident response and disclosure runbook](../operations/incident-response.md) - drafted for
  GA readiness; contacts, legal timelines, and exercises require human ownership.

Related material:

- [Architecture](../architecture.md)
- [ADR 0001: layered solution boundaries](../adr/0001-layered-solution-boundaries.md)
- [ADR 0002: persistence baseline](../adr/0002-persistence-baseline.md)
- [Database development](../database.md)
- [Observability and redaction](../observability.md)
- [Safety invariants](../../.github/copilot-instructions.md)

- [Compliance control mapping (draft)](../compliance/control-mapping.md) - SOC 2, ISO 27001, and OWASP ASVS evidence mapping for issue #48. Not a certification; human review required.

- [Internal security assessment (December 2026)](internal-assessment-2026-12.md) - internal pre-assessment; not a substitute for the independent #47 assessment.

- [M7 GA risk acceptance (time-bound)](risk-acceptance-2026-12.md) - human-owner exception for the missing independent assessment and compliance review; expires 2027-03-12.
