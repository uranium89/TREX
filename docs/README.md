# TREX documentation

This index covers every documentation area in the repository. Start with the
[user wiki](wiki/Home.md) for task-oriented guides, or use the engineering references
below.

## User guides

- [wiki/Home.md](wiki/Home.md) — persona-based "How to Use" guides (Getting Started,
  Configuration & Deployment, Engagement Lifecycle & RoE, Analyst Workflow, System
  Administration, MCP Agent Integration).
- [ui.md](ui.md) — operator console behavior, safety invariants, and verification commands.

## Engineering references

- [architecture.md](architecture.md) — project layout, dependency rules, and runtime
  composition.
- [adr/](adr/) — architecture decision records (immutable history; later ADRs supersede
  parts of earlier ones, e.g. ADR 0046 for the frontend).
- [database.md](database.md) — PostgreSQL setup, migrations, and tenant isolation.

## Operations

- [operations/](operations/) — Docker Compose deployment, account login operations,
  HA/backup, incident response, MCP server operations, and validation results.

## Security

- [security/](security/) — threat model, tenant isolation, identity/RBAC, secrets/KMS,
  evidence handling, retention/legal hold, and assessment records.

## Release engineering

- [release-engineering/](release-engineering/) — release process and the release-notes
  template.

## Compliance

- [compliance/](compliance/) — control mapping.

## Cross-cutting

- [llm.md](llm.md) — LLM gateway configuration and budgets.
- [observability.md](observability.md) — OpenTelemetry, logging, and redaction.
- [ci.md](ci.md) — required CI checks and local equivalents.
- [slo.md](slo.md) — service-level objectives.
