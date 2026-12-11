# ADR 0036: HA deployment, planner leadership, and drain

- Status: Accepted
- Date: 2026-12-11
- Issue: #40

## Context

TREX must run multiple API replicas without duplicate scheduling, lose no audit/evidence/
budget state on shutdown, and have a repeatable Kubernetes deployment and recovery story.

## Decision

- Provide a Helm chart with API replicas, rolling update, probes, resources, HPA, PDB,
  network policy, non-root/read-only security contexts, ConfigMap, and an external Secret
  reference. Workers are gated until a dedicated worker host is deployed.
- Add `PostgresPlannerLeadership` using a PostgreSQL advisory lock; only the lock holder
  plans. The lock is connection-scoped and released on shutdown.
- Document graceful drain: stop claiming work, finish/release the current intent, complete
  audit/evidence/budget writes within the termination grace period, and release leadership.
- Document backup/restore and upgrade/rollback verification steps.
- Validate the chart with `helm lint`/`helm template` when Helm is available.

## Consequences

- API replicas are stateless and horizontally scalable.
- Planner duplication is prevented across replicas; a lost connection safely releases
  leadership.
- Worker enablement requires a real worker entrypoint; the chart does not pretend the API
  process is a worker.
- Recovery objectives are deployment-specific and must be measured, not assumed.

## Verification

- `PlannerLeadershipTests`: only one replica acquires leadership; release allows takeover.
- `HelmChartTests`: chart contains replicas, probes, resources, security contexts, HPA, PDB,
  network policy, and no literal secret values.
- `deploy/helm/trex/verify.sh` renders the chart with and without workers.
