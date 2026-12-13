# TREX — How to Use

TREX is a self-hosted platform for **authorized** security assessments. It coordinates
AI-assisted assessment work under human governance: nothing runs without an approved
Rules of Engagement (RoE), every action is checked against scope and policy, sensitive
actions pause for human approval, and everything is recorded as evidence.

This wiki is the task-oriented "How to Use" documentation. Engineering references live
in the [`docs/`](../README.md) folder next to it; decisions live in
[`docs/adr/`](../adr/).

> **Authorized use only.** Never assess a target you do not have explicit written
> authorization to test. TREX fails closed: without an approved RoE, in-scope targets,
> and (where required) human approvals, work does not run.

## Start by role

| Role | Start here |
| --- | --- |
| **New operators** | [Getting Started](Getting-Started.md) — install TREX, create the first admin, sign in. |
| **Assessment leads & approvers** | [Engagement Lifecycle & RoE](Engagement-Lifecycle-and-RoE.md) — draft → approve → run → stop, and how approvals work. |
| **Security analysts** | [Analyst Workflow Guide](Analyst-Workflow-Guide.md) — findings, traffic, exploration graph, retests, and reports. |
| **Platform admins** | [System Administration](System-Administration.md) and [Configuration & Deployment](Configuration-and-Deployment.md). |
| **AI agent integrators** | [MCP Agent Integration](MCP-Agent-Integration.md) — connect external agents to `POST /mcp` safely. |

## Glossary

- **Engagement** — one governed assessment unit of work, with its own RoE, policy,
  evidence, and audit trail. An engagement moves through the states
  `Draft → PendingApproval → Approved → Running → Paused → Completed/Aborted`.
- **Rules of Engagement (RoE)** — the immutable, separately approved authorization
  record for an engagement: who authorized it, the target scope (allow/deny rules),
  the validity window, permitted action classes, and rate limits. Approved RoEs are
  read-only; changes require a new draft and a new approval by another human.
- **Action Policy** — per-engagement rules mapping action classes (Passive,
  ActiveRead, ActiveIntrusive, Destructive) to outcomes (auto-allow, require approval,
  forbid). Destructive actions always need individual human approval.
- **Scope Engine** — the server-side check that decides whether a host/port is inside
  the approved RoE before any action runs. The UI's scope check tool calls the same
  engine; the UI itself never authorizes anything.
- **Evidence Bundle** — the tamper-evident, content-addressed record of what was
  observed (captured request/response bodies digest-referenced by hash), used to prove
  findings without retaining raw secrets.
- **Finding & Retest** — a finding is a claim (e.g. "stored XSS on /search") with CVSS
  severity. It becomes **Verified** only when bound to stored evidence plus a matching
  quote. A **retest** re-checks a finding after a fix and records the result
  (`Fixed`, `StillReproducible`, `CannotConfirm`).
- **Stop / Kill Switch** — engagement-level pause/abort and the global emergency stop
  that halts all work across tenants. Stops are audited and can be cleared by an
  operator with a recorded reason.
- **MCP Agent Key** — a tenant-scoped, capability-bound machine credential for external
  AI agents using the Model Context Protocol server at `POST /mcp`. Keys are shown
  once at creation, stored only as hashes, and revocable. Agents act as audited
  `ServiceAccount` actors and still cannot bypass approval or self-approve.
