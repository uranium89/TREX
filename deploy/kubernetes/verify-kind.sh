#!/usr/bin/env bash
# Validate the TREX Helm chart install/upgrade/rollback path on a disposable kind cluster
# with an in-cluster PostgreSQL instance. This is a chart/HA smoke test, not a managed-
# database validation. No model or assessment target is contacted.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"

for command in docker kind kubectl helm curl; do
  command -v "$command" >/dev/null 2>&1 || {
    echo "Missing required command: ${command}" >&2
    exit 1
  }
done

cluster="${TREX_KIND_CLUSTER:-trex-validation}"
namespace="trex"
release="trex"
image="trex-api:kind"
db_password="${TREX_KIND_DB_PASSWORD:-validation-only}"
port_forward_pid=""

cleanup() {
  if [[ -n "$port_forward_pid" ]]; then
    kill "$port_forward_pid" >/dev/null 2>&1 || true
  fi
  helm uninstall "$release" --namespace "$namespace" >/dev/null 2>&1 || true
  kind delete cluster --name "$cluster" >/dev/null 2>&1 || true
}
trap cleanup EXIT

echo "Building ${image}..."
docker build --file Dockerfile --tag "$image" .

echo "Creating kind cluster ${cluster}..."
kind delete cluster --name "$cluster" >/dev/null 2>&1 || true
kind create cluster --name "$cluster" --wait 180s
kind load docker-image "$image" --name "$cluster"

kubectl create namespace "$namespace" --dry-run=client -o yaml | kubectl apply -f - >/dev/null

kubectl -n "$namespace" apply -f - <<YAML
apiVersion: apps/v1
kind: Deployment
metadata:
  name: trex-postgres
  namespace: ${namespace}
spec:
  replicas: 1
  selector:
    matchLabels:
      app: trex-postgres
  template:
    metadata:
      labels:
        app: trex-postgres
    spec:
      containers:
        - name: postgres
          image: postgres:17-alpine@sha256:69bacad2d537e24ac7f3e54cf875c3f0c2e8a985a40db3f63d27ab777748cd67
          env:
            - name: POSTGRES_DB
              value: trex
            - name: POSTGRES_USER
              value: trex
            - name: POSTGRES_PASSWORD
              value: ${db_password}
          ports:
            - name: postgres
              containerPort: 5432
          readinessProbe:
            exec:
              command: ["pg_isready", "-U", "trex", "-d", "trex"]
            initialDelaySeconds: 3
            periodSeconds: 3
          volumeMounts:
            - name: data
              mountPath: /var/lib/postgresql/data
      volumes:
        - name: data
          emptyDir: {}
---
apiVersion: v1
kind: Service
metadata:
  name: trex-postgres
  namespace: ${namespace}
spec:
  selector:
    app: trex-postgres
  ports:
    - name: postgres
      port: 5432
      targetPort: postgres
YAML

kubectl -n "$namespace" rollout status deployment/trex-postgres --timeout=180s
kubectl -n "$namespace" create secret generic trex-secrets \
  --from-literal="ConnectionStrings__Trex=Host=trex-postgres;Port=5432;Database=trex;Username=trex;Password=${db_password}" \
  --dry-run=client -o yaml | kubectl apply -f - >/dev/null

helm_install() {
  local replicas="$1"
  helm upgrade --install "$release" deploy/helm/trex \
    --namespace "$namespace" \
    --wait \
    --timeout 5m \
    --set fullnameOverride=trex \
    --set image.repository=trex-api \
    --set image.tag=kind \
    --set image.pullPolicy=Never \
    --set "api.replicas=${replicas}" \
    --set existingSecret=trex-secrets \
    --set config.Database__AutoMigrate=true \
    --set config.Oidc__Authority= \
    --set config.Oidc__Audience=trex-api
}

echo "Installing chart..."
helm_install 2
kubectl -n "$namespace" rollout status deployment/trex-api --timeout=300s

kubectl -n "$namespace" port-forward service/trex 18082:80 >/tmp/trex-kind-port-forward.log 2>&1 &
port_forward_pid=$!
sleep 3
curl --fail --silent --show-error http://127.0.0.1:18082/health >/dev/null
kill "$port_forward_pid" || true
port_forward_pid=""
echo "Readiness endpoint passed."

echo "Upgrading to 3 replicas..."
helm_install 3
kubectl -n "$namespace" rollout status deployment/trex-api --timeout=300s
ready="$(kubectl -n "$namespace" get deployment trex-api -o jsonpath='{.status.readyReplicas}')"
[[ "$ready" == "3" ]] || { echo "Expected 3 ready replicas, got ${ready}." >&2; exit 1; }

echo "Rolling back to revision 1..."
helm rollback "$release" 1 --namespace "$namespace" --wait --timeout 5m
kubectl -n "$namespace" rollout status deployment/trex-api --timeout=300s
ready="$(kubectl -n "$namespace" get deployment trex-api -o jsonpath='{.status.readyReplicas}')"
[[ "$ready" == "2" ]] || { echo "Expected 2 ready replicas after rollback, got ${ready}." >&2; exit 1; }

kubectl -n "$namespace" get pdb,hpa,networkpolicy,deployment
echo "Kubernetes chart validation passed."
