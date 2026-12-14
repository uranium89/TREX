#!/usr/bin/env bash
# Playwright E2E runner (M14, #270): stands up a disposable full stack
# (PostgreSQL + Trex.Api + built web UI) in an isolated Compose project,
# seeds synthetic accounts, runs the Playwright suite in that stack, and
# always tears the stack (volumes included) down.
#
# Safety posture:
# - Every published port binds to 127.0.0.1 (asserted below).
# - Header identity fallback is DISABLED: specs prove real account login
#   through the HttpOnly trex_session cookie.
# - Seeded passwords are synthetic throwaway constants for a database that
#   is destroyed on exit. They are overridable via env, passed to
#   Trex.Admin on stdin only, and never echoed.
# - No real model, target, or non-local endpoint is contacted.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"

# Seeding shells out to the .NET 10 SDK (Trex.Admin). CI installs it via
# setup-dotnet; locally it may live in ~/.dotnet without being on PATH.
dotnet_bin="$(command -v dotnet || true)"
if [[ -z "$dotnet_bin" && -x "$HOME/.dotnet/dotnet" ]]; then
  dotnet_bin="$HOME/.dotnet/dotnet"
fi
if [[ -z "$dotnet_bin" ]]; then
  echo "The .NET 10 SDK is required to seed E2E accounts (dotnet not found)." >&2
  exit 1
fi

compose=(docker compose --project-name trex-e2e --profile ui -f compose.yaml -f deploy/e2e/compose.e2e.yaml)

cookie_jar="$(mktemp)"
response_body="$(mktemp)"

cleanup() {
  "${compose[@]}" down --volumes --remove-orphans >/dev/null 2>&1 || true
  rm -f "$cookie_jar" "$response_body"
}
trap cleanup EXIT

export TREX_DB_PASSWORD="${TREX_DB_PASSWORD:-e2e-compose-only-password}"
export TREX_ALLOW_HEADER_FALLBACK=false
export TREX_LOCAL_ACCOUNTS_ENABLED=true
export TREX_API_PORT="${TREX_API_PORT:-18080}"
export TREX_WEB_PORT="${TREX_WEB_PORT:-18081}"
export TREX_E2E_DB_PORT="${TREX_E2E_DB_PORT:-15432}"

# Password words are deliberately neutral: the password policy rejects any
# password containing a token of the account email (e.g. "operator").
export TREX_E2E_ADMIN_EMAIL="${TREX_E2E_ADMIN_EMAIL:-e2e-admin@example.com}"
export TREX_E2E_ADMIN_PASSWORD="${TREX_E2E_ADMIN_PASSWORD:-E2e-Harbor-Cobalt-9!}"
export TREX_E2E_OPERATOR_EMAIL="${TREX_E2E_OPERATOR_EMAIL:-e2e-operator@example.com}"
export TREX_E2E_OPERATOR_PASSWORD="${TREX_E2E_OPERATOR_PASSWORD:-E2e-Summit-Velvet-9!}"
export TREX_E2E_OTHER_EMAIL="${TREX_E2E_OTHER_EMAIL:-e2e-other@example.com}"
export TREX_E2E_OTHER_PASSWORD="${TREX_E2E_OTHER_PASSWORD:-E2e-Birch-Lantern-9!}"
export TREX_E2E_TENANT="${TREX_E2E_TENANT:-default}"
export TREX_E2E_OTHER_TENANT="${TREX_E2E_OTHER_TENANT:-e2e-other}"

web_base_url="http://127.0.0.1:${TREX_WEB_PORT}"
api_base_url="http://127.0.0.1:${TREX_API_PORT}"

assert_loopback() {
  local service="$1" container_port="$2" published
  published="$("${compose[@]}" port "$service" "$container_port" | awk -F: '{print $1}')"
  if [[ "$published" != "127.0.0.1" ]]; then
    echo "Service ${service} must bind to 127.0.0.1 (got ${published})." >&2
    exit 1
  fi
}

echo "Starting the disposable E2E stack (project trex-e2e)..."
if [[ "${TREX_SKIP_BUILD:-0}" != "1" ]]; then
  "${compose[@]}" build
fi
"${compose[@]}" up --detach --wait --wait-timeout 180

assert_loopback api 8080
assert_loopback web 8080
assert_loopback db 5432

curl --fail --silent --show-error "${api_base_url}/health" >/dev/null
curl --fail --silent --show-error "${web_base_url}/health" >/dev/null
curl --fail --silent --show-error "${web_base_url}/" >/dev/null
curl --fail --silent --show-error "${web_base_url}/auth/config" >/dev/null
echo "Stack healthy. Seeding synthetic accounts..."

# Admin + other-tenant accounts via Trex.Admin (passwords on stdin only).
export ConnectionStrings__Trex="Host=127.0.0.1;Port=${TREX_E2E_DB_PORT};Database=trex;Username=trex;Password=${TREX_DB_PASSWORD}"
printf '%s\n' "$TREX_E2E_ADMIN_PASSWORD" | "$dotnet_bin" run --project tools/Trex.Admin -- \
  create-admin --tenant "$TREX_E2E_TENANT" --email "$TREX_E2E_ADMIN_EMAIL" --display-name "E2E Admin"
printf '%s\n' "$TREX_E2E_OTHER_PASSWORD" | "$dotnet_bin" run --project tools/Trex.Admin -- \
  create-admin --tenant "$TREX_E2E_OTHER_TENANT" --email "$TREX_E2E_OTHER_EMAIL" --display-name "E2E Other Tenant"

# Operator account via the authenticated accounts API, through the web proxy
# (same-origin Origin header satisfies SpaOriginGuardMiddleware).
login_payload="$(python3 -c 'import json, os; print(json.dumps({"email": os.environ["TREX_E2E_ADMIN_EMAIL"], "password": os.environ["TREX_E2E_ADMIN_PASSWORD"]}))')"
login_code="$(curl --silent --show-error -o "$response_body" -w '%{http_code}' \
  -c "$cookie_jar" \
  --header 'Content-Type: application/json' \
  --header "Origin: ${web_base_url}" \
  --data "$login_payload" \
  "${web_base_url}/auth/accounts/login")"
if [[ "$login_code" != "200" ]]; then
  echo "Seed admin login failed (HTTP ${login_code})." >&2
  exit 1
fi

operator_payload="$(python3 -c 'import json, os; print(json.dumps({"email": os.environ["TREX_E2E_OPERATOR_EMAIL"], "displayName": "E2E Operator", "password": os.environ["TREX_E2E_OPERATOR_PASSWORD"], "roles": ["Operator"]}))')"
create_code="$(curl --silent --show-error -o "$response_body" -w '%{http_code}' \
  -b "$cookie_jar" \
  --header 'Content-Type: application/json' \
  --header "Origin: ${web_base_url}" \
  --data "$operator_payload" \
  "${web_base_url}/api/identity/accounts")"
case "$create_code" in
  2*) ;;
  *)
    echo "Seed operator creation failed (HTTP ${create_code})." >&2
    exit 1
    ;;
esac

echo "Seeded accounts: ${TREX_E2E_ADMIN_EMAIL} (Admin), ${TREX_E2E_OPERATOR_EMAIL} (Operator), ${TREX_E2E_OTHER_EMAIL} (Admin, other tenant)."
echo "Running Playwright against ${web_base_url} (DB/API containers torn down on exit)..."

export PLAYWRIGHT_BASE_URL="$web_base_url"
export TREX_E2E_API_URL="$api_base_url"

if [[ ! -d frontend/node_modules ]]; then
  npm --prefix frontend ci
fi

# All extra arguments are forwarded to Playwright (e.g. --grep smoke).
npm --prefix frontend run test:e2e -- "$@"
