#!/usr/bin/env sh
set -eu
if ! command -v helm >/dev/null 2>&1; then
  echo "helm is not installed; skipping chart rendering" >&2
  exit 0
fi
helm lint "$(dirname "$0")"
helm template trex "$(dirname "$0")" >/dev/null
helm template trex "$(dirname "$0")" --set worker.enabled=true >/dev/null
echo "Helm chart is valid."
