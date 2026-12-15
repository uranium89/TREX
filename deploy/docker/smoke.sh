#!/usr/bin/env bash
# CI/local smoke test for the Docker Compose deployment. Uses only local fixtures:
# disposable PostgreSQL, local API/web, synthetic governance data, and no model or target
# traffic. It temporarily enables the header identity fallback because the Compose stack is
# bound to 127.0.0.1 and is torn down at the end.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"

compose=(docker compose --profile ui -f compose.yaml)

cleanup() {
  "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
}
trap cleanup EXIT

export TREX_DB_PASSWORD="${TREX_DB_PASSWORD:-compose-smoke-only-password}"
export TREX_ALLOW_HEADER_FALLBACK=true
export TREX_API_PORT="${TREX_API_PORT:-18080}"
export TREX_WEB_PORT="${TREX_WEB_PORT:-18081}"

echo "Starting the Compose stack..."
if [[ "${TREX_SKIP_BUILD:-0}" != "1" ]]; then
  "${compose[@]}" build
fi
"${compose[@]}" up --detach --wait --wait-timeout 180

api_port="$("${compose[@]}" port api 8080 | awk -F: '{print $NF}')"
web_port="$("${compose[@]}" port web 8080 | awk -F: '{print $NF}')"
[[ -n "$api_port" && -n "$web_port" ]] || {
  echo "Could not resolve published API/web ports." >&2
  exit 1
}

db_port="$("${compose[@]}" port db 5432 2>/dev/null || true)"
if [[ "$db_port" =~ ^(127\.0\.0\.1|0\.0\.0\.0|\[::\]):[0-9]+$ ]]; then
  echo "PostgreSQL must not be published to the host (got ${db_port})." >&2
  exit 1
fi

api_host="$("${compose[@]}" port api 8080 | awk -F: '{print $1}')"
web_host="$("${compose[@]}" port web 8080 | awk -F: '{print $1}')"
[[ "$api_host" == "127.0.0.1" && "$web_host" == "127.0.0.1" ]] || {
  echo "API/web must bind to 127.0.0.1 by default (got ${api_host}/${web_host})." >&2
  exit 1
}

curl --fail --silent --show-error "http://127.0.0.1:${web_port}/health" >/dev/null
echo "Web readiness passed."

curl --fail --silent --show-error "http://127.0.0.1:${web_port}/" >/dev/null
echo "SPA shell served by the web container."

curl --fail --silent --show-error "http://127.0.0.1:${web_port}/auth/config" >/dev/null
echo "API proxying through the web container passed."

curl --fail --silent --show-error "http://127.0.0.1:${web_port}/upstream-health" >/dev/null
echo "Web upstream readiness passed."

response="$(curl --fail --silent --show-error \
  --request POST \
  --header 'Content-Type: application/json' \
  --header 'X-Actor-Id: compose-smoke' \
  --header 'X-Tenant-Id: compose-smoke' \
  --data '{"name":"compose smoke"}' \
  "http://127.0.0.1:${api_port}/api/governance/engagements")"
engagement_id="$(printf '%s' "$response" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
echo "Created engagement ${engagement_id}."

echo "Restarting the stack while preserving volumes..."
"${compose[@]}" down
"${compose[@]}" up --detach --wait --wait-timeout 180

curl --fail --silent --show-error \
  --header 'X-Actor-Id: compose-smoke' \
  --header 'X-Tenant-Id: compose-smoke' \
  "http://127.0.0.1:${api_port}/api/governance/engagements/${engagement_id}" >/dev/null
echo "Persistence check passed across a stack restart."

# Fail-fast: with a dead upstream the web container must report unhealthy,
# /health must stay 200, /upstream-health must return 503, and proxied routes
# must render the actionable 502 page. Short healthcheck timings keep this fast.
echo "Checking fail-fast behavior with a dead API upstream..."
dead_override="$(mktemp)"
cat >"$dead_override" <<'EOF'
services:
  web:
    environment:
      TREX_API_UPSTREAM: http://127.0.0.1:9
    healthcheck:
      interval: 2s
      timeout: 2s
      retries: 2
      start_period: 0s
EOF
compose_dead=(docker compose --profile ui -f compose.yaml -f "$dead_override")
"${compose_dead[@]}" up --detach --no-deps --force-recreate web
rm -f "$dead_override"

curl --fail --silent --show-error "http://127.0.0.1:${web_port}/health" >/dev/null
upstream_code="$(curl --silent --output /dev/null --write-out '%{http_code}' "http://127.0.0.1:${web_port}/upstream-health")"
[[ "$upstream_code" == "503" ]] || {
  echo "Expected /upstream-health to return 503 with a dead upstream (got ${upstream_code})." >&2
  exit 1
}

body="$(mktemp)"
proxy_code="$(curl --silent --output "$body" --write-out '%{http_code}' "http://127.0.0.1:${web_port}/auth/config")"
[[ "$proxy_code" == "502" ]] || {
  echo "Expected /auth/config to return 502 with a dead upstream (got ${proxy_code})." >&2
  exit 1
}
grep -q "TREX API unreachable" "$body" || {
  echo "Expected the actionable 502 guidance page on /auth/config." >&2
  exit 1
}
rm -f "$body"

web_container="$("${compose[@]}" ps --format '{{.Name}}' web)"
health=""
for _ in $(seq 1 30); do
  health="$(docker inspect --format '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$web_container" 2>/dev/null || true)"
  [[ "$health" == "unhealthy" ]] && break
  sleep 1
done
[[ "$health" == "unhealthy" ]] || {
  echo "Expected the web container to become unhealthy with a dead upstream (got ${health:-none})." >&2
  exit 1
}
echo "Fail-fast checks passed: web unhealthy, /health 200, /upstream-health 503, actionable 502 page."

echo "Compose smoke test passed."
