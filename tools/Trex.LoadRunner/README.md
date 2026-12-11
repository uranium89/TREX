# TREX load runner

Repeatable smoke/soak harness for the API, governance controls, queue claims, budget
enforcement, and evidence capture. It starts an isolated PostgreSQL container, hosts the
real API in-process, and uses synthetic governance data with literal IP targets. It never
contacts a model provider or an external assessment target.

```sh
./deploy/load/run.sh smoke
./deploy/load/run.sh soak --soak-seconds 900
./deploy/load/run.sh smoke --concurrency 32 --skip-soak
```

Reports are written to `artifacts/load/latest.json` and `latest.md`. The command exits
non-zero when an SLO assertion fails. See `docs/slo.md` for the objectives, assumptions, and
committed results.
