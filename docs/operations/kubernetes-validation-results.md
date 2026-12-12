# Kubernetes chart validation results

Date: 2026-12-12. Scope: Helm chart install/upgrade/rollback on a disposable **kind**
cluster with an in-cluster PostgreSQL instance. This is not a managed-PostgreSQL validation;
that remains tracked in #145.

## Environment

| Item | Value |
| --- | --- |
| kind | `v0.33.0` |
| Kubernetes | `v1.37.0` (kind node image `kindest/node:v1.37.0`) |
| Helm | `v3.19.0` |
| Docker | `29.1.3` |
| Chart | `trex-0.1.2` |
| Database | `postgres:17-alpine` in-cluster, digest-pinned |
| API image | locally built `trex-api:kind`, loaded into kind |
| Identity | OIDC intentionally unset for the health check; API header fallback remained `false` |

## Procedure

```sh
PATH=/tmp:$PATH ./deploy/kubernetes/verify-kind.sh
```

The script builds the API image, creates a disposable kind cluster, applies an in-cluster
PostgreSQL Deployment/Service, creates `trex-secrets`, installs the chart with 2 API replicas,
checks `/health`, upgrades to 3 replicas, rolls back to revision 1, and removes the cluster.
It does not contact a model or an assessment target.

## Results

| Step | Result |
| --- | --- |
| Clean install | `deployed`, revision 1, API `2/2` ready |
| Readiness `/health` | `200` via a port-forwarded Service |
| Upgrade to 3 replicas | revision 2, API `3/3` ready |
| Rollback to revision 1 | revision 3, API `2/2` ready |
| PDB | `trex-api`, `minAvailable: 1`, allowed disruptions `1` |
| HPA | `trex-api`, min 2 / max 6, CPU target 70%; metrics unavailable without metrics-server |
| NetworkPolicy | default policy present, stable selector `app.kubernetes.io/name` + `instance` |
| PostgreSQL | in-cluster `1/1` ready; migrations completed on API startup |

Approximate timings observed on the validation host:

- kind cluster creation + readiness: ~21 s
- Helm install + rollout: ~30 s
- Helm upgrade to 3 replicas: ~15 s
- Helm rollback: <1 s plus rollout

## Defects found and fixed

1. **DNS egress was blocked by the default NetworkPolicy.** The API pods crash-looped with
   `SocketException: Resource temporarily unavailable` while resolving `trex-postgres`.
   The policy only allowed TCP 5432/443/8200. Added UDP/TCP 53 egress to the `kube-system`
   namespace; the install then completed and `/health` passed.
2. **Chart/version labels were part of immutable Deployment selectors.** The first upgrade
   failed with `field is immutable` because `helm.sh/chart` and `app.kubernetes.io/version`
   were in `spec.selector.matchLabels`. Added stable `trex.selectorLabels`
   (`app.kubernetes.io/name` + `app.kubernetes.io/instance`) for Deployments, Services, PDB,
   and NetworkPolicy; full metadata labels remain on objects.

Both fixes are covered by `HelmChartTests` assertions for DNS egress and stable selectors.

## Limitations

- Managed PostgreSQL, TLS/CA configuration, failover, and backup/PITR behavior are **not**
  validated; tracked in #145.
- HPA scaling was not observed because kind does not run metrics-server by default.
- Single-node kind does not prove multi-node PDB drain, node failure, or planner leadership
  under real disruption.
- The worker Deployment remains disabled until a dedicated worker entrypoint exists.
- OIDC was not configured; only the unauthenticated `/health` endpoint was checked.
