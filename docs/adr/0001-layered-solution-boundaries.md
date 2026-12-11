# ADR 0001: Layered solution boundaries

- Status: Accepted
- Date: 2026-12-11
- Issue: #9

## Context

TREX will coordinate autonomous security-assessment work. Authorization, scope, evidence,
and audit decisions must remain reviewable and testable even when the system is under
adversarial input from models, tools, and targets.

## Decision

Adopt a layered .NET solution with a dependency direction that points inward:

```text
Api / Web / Agents / Sandbox.Runner  ->  Infrastructure  ->  Application  ->  Domain
```

- `Trex.Domain` has no project or framework dependencies beyond the base class library.
- `Trex.Application` may reference only `Trex.Domain` and defines ports.
- `Trex.Infrastructure` implements ports using concrete technologies.
- Hosts (`Api`, `Web`, `Agents`, `Sandbox.Runner`) compose the layers. Web, Agents, and the
  sandbox runner deliberately do not reference infrastructure.
- Provider SDKs are allowed only in infrastructure adapters.

A reflection-based architecture test enforces the intended `Trex.*` references.

## Consequences

- Domain and application tests run without Docker, PostgreSQL, a model, or network access.
- Infrastructure can be replaced or faked without changing policy code.
- Composition roots contain wiring only; business rules added there should be moved inward.
- New projects must be added to the architecture test and their allowed references decided
  explicitly.
