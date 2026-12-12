# HA deployment, drain, and backup/restore

## Deployment

`deploy/helm/trex` provides:

- API Deployment with rolling updates (`maxUnavailable: 0`), readiness/liveness probes,
  resource requests/limits, non-root/read-only container security, and a PDB.
- HPA on CPU.
- Optional worker Deployment (enable when a worker host is deployed; it sets
  `TREX_ROLE=worker` for that image entrypoint).
- Service, optional Ingress, ConfigMap for non-secret settings, and a reference to a
  pre-created Secret (`existingSecret`). Never put secrets in `values.yaml`.
- NetworkPolicy defaulting to PostgreSQL, HTTPS, and Vault egress plus namespace ingress.

Validate locally with `deploy/helm/trex/verify.sh` (requires Helm). A kind-based
install/upgrade/rollback validation and the defects it found are recorded in
[kubernetes-validation-results.md](kubernetes-validation-results.md). Managed PostgreSQL
remains tracked in #145.

## Statelessness and leadership

- API replicas are stateless; sessions and all state live in PostgreSQL/object storage.
- Planner scheduling uses a PostgreSQL advisory lock (`PostgresPlannerLeadership`), so only
  one replica plans at a time. Losing the connection releases the lock.
- Workers must be idempotent and lease intents; do not run two schedulers outside the lock.

## Graceful drain

- API: rolling update with `maxUnavailable: 0`; in-flight requests finish within
  `terminationGracePeriodSeconds`.
- Worker: set `terminationGracePeriodSeconds` (default 90) and stop claiming new work on
  SIGTERM, finish or release the current intent, then exit. Audit/evidence/budget writes must
  complete before exit; never bypass the kill switch.
- The planner releases leadership on shutdown so another replica can take over.

## Backup and restore

1. Back up PostgreSQL with the provider's consistent snapshot/PITR mechanism.
2. Back up encrypted archive/evidence object storage and retain KMS wrapping keys for the
   same window.
3. Restore into a new environment, run migrations, and verify:
   - audit hash chain verification;
   - a sample evidence bundle signature/hash;
   - tenant isolation smoke test;
   - a completed engagement archive restore.
4. Document actual RPO/RTO per deployment; the application does not claim a fixed target.

## Upgrade/rollback

- Deploy the signed image by digest from the release manifest. Verify the signature and
  provenance first; see [docs/release-engineering/release-process.md](../release-engineering/release-process.md).
- Apply migrations through the normal startup migrator (advisory-locked) or a job with the
  same lock; never run concurrent migrations.
- Roll back the image and, if the schema change is not backward compatible, restore the
  database snapshot per the runbook. Test both paths in a staging deployment.
- The release workflow verifies clean install, image upgrade, and rollback against a
  disposable PostgreSQL database before publishing.
