#!/usr/bin/env sh
set -eu
if ! command -v helm >/dev/null 2>&1; then
  echo "helm is not installed; skipping chart rendering" >&2
  exit 0
fi
helm lint "$(dirname "$0")"
helm template trex "$(dirname "$0")" >/dev/null
helm template trex "$(dirname "$0")" --set worker.enabled=true >/dev/null
helm template trex "$(dirname "$0")" --set web.enabled=true >/dev/null
helm template trex "$(dirname "$0")" --set web.enabled=true --set ingress.enabled=true \
  | grep -q -- "-web" \
  || { echo "Web deployment/service and ingress routing are missing when web.enabled=true" >&2; exit 1; }

# The NetworkPolicy must not open ingress to every namespace, and the release's own
# pods must be able to reach the API (web -> API on the API port).
policy=$(helm template trex "$(dirname "$0")" | sed -n '/kind: NetworkPolicy/,/^---$/p')
printf '%s\n' "$policy" | sed -n '/^  ingress:/,/^  egress:/p' | grep -q 'namespaceSelector: {}' \
  && { echo "NetworkPolicy ingress is open to every namespace" >&2; exit 1; }
printf '%s\n' "$policy" | grep -q 'kubernetes.io/metadata.name: ingress-nginx' \
  || { echo "NetworkPolicy does not restrict ingress to the ingress controller" >&2; exit 1; }
printf '%s\n' "$policy" | sed -n '/^  egress:/,$p' | grep -q 'port: 8080' \
  || { echo "NetworkPolicy egress does not allow the web tier to reach the API" >&2; exit 1; }

echo "Helm chart is valid."
