#!/usr/bin/env bash
# Verify a release image through a clean install, an image upgrade, and a rollback against a
# disposable PostgreSQL database. This uses the release-verification Compose stack, not a
# production deployment. It never contacts a model provider or an assessment target.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
image_a="${TREX_IMAGE:-trex-api:release-verify-a}"
image_b="${TREX_IMAGE_B:-trex-api:release-verify-b}"
port="${TREX_VERIFY_PORT:-18080}"
export TREX_IMAGE="$image_a"
compose=(docker compose -f "$root/deploy/release-verify/compose.yaml")

cleanup() {
  "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
}
trap cleanup EXIT

if [[ "${TREX_SKIP_BUILD:-0}" != "1" ]]; then
  echo "Building release verification image ${image_a}..."
  docker build --file "$root/Dockerfile" --tag "$image_a" "$root"
fi

docker tag "$image_a" "$image_b"

wait_for_health() {
  for _ in $(seq 1 120); do
    if curl --fail --silent --show-error "http://127.0.0.1:${port}/health" >/dev/null 2>&1; then
      return 0
    fi
    sleep 1
  done
  echo "API did not become healthy within 120 seconds." >&2
  "${compose[@]}" logs api >&2 || true
  return 1
}

start_api() {
  TREX_IMAGE="$1" "${compose[@]}" up --detach --force-recreate api >/dev/null
  wait_for_health
}

create_engagement() {
  curl --fail --silent --show-error \
    --request POST \
    --header 'Content-Type: application/json' \
    --header 'X-Actor-Id: release-verifier' \
    --header 'X-Tenant-Id: release-verification' \
    --data '{"name":"release verification"}' \
    "http://127.0.0.1:${port}/api/governance/engagements"
}

assert_engagement() {
  curl --fail --silent --show-error \
    --header 'X-Actor-Id: release-verifier' \
    --header 'X-Tenant-Id: release-verification' \
    "http://127.0.0.1:${port}/api/governance/engagements/$1" >/dev/null
}

echo "Cold start: clean install with ${image_a}"
cleanup
start_api "$image_a"
response="$(create_engagement)"
engagement_id="$(printf '%s' "$response" | python3 -c 'import json,sys; print(json.load(sys.stdin)["id"])')"
assert_engagement "$engagement_id"
echo "Created engagement ${engagement_id}"

echo "Upgrade: ${image_b}"
start_api "$image_b"
assert_engagement "$engagement_id"

echo "Rollback: ${image_a}"
start_api "$image_a"
assert_engagement "$engagement_id"

migration_count="$("${compose[@]}" exec -T db psql -U trex -d trex -tAc \
  'SELECT count(*) FROM "__EFMigrationsHistory";' | tr -d '[:space:]')"
if [[ ! "$migration_count" =~ ^[0-9]+$ ]] || [[ "$migration_count" -lt 1 ]]; then
  echo "Migration history check failed: '${migration_count}'" >&2
  exit 1
fi

echo "Release verification passed: clean install, upgrade, rollback, and ${migration_count} migrations."
