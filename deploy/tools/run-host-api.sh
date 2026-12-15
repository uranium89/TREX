#!/usr/bin/env bash
# Start Trex.Api on the host for the ADR 0047 local evaluation topology.
#
# In that topology the web container proxies to http://host.docker.internal:8090,
# so the API must listen on 127.0.0.1:8090 (never 0.0.0.0) and use the Compose
# PostgreSQL, which is published on 127.0.0.1:5433 for this topology.
#
# Prerequisites:
#   - .NET 10 SDK
#   - The Compose database: docker compose up -d db
#   - TREX_DB_PASSWORD in the environment or in the repository .env file
#     (see .env.example; the password is never echoed by this script)
#
# Usage: deploy/tools/run-host-api.sh
#
# This topology is for local evaluation only. Keep it on loopback: it bypasses
# the container network boundary and exposes the API/MCP endpoints on the host.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$root"

# Same .NET location pattern as deploy/e2e/run.sh: CI has dotnet on PATH,
# local installs often live in ~/.dotnet without being on PATH.
dotnet_bin="$(command -v dotnet || true)"
if [[ -z "$dotnet_bin" && -x "$HOME/.dotnet/dotnet" ]]; then
  dotnet_bin="$HOME/.dotnet/dotnet"
fi
if [[ -z "$dotnet_bin" ]]; then
  echo "The .NET 10 SDK is required to run the host API (dotnet not found)." >&2
  exit 1
fi

# Read one value from .env without sourcing it. Values are never printed.
env_value() {
  local key="$1" line
  [[ -f "$root/.env" ]] || return 0
  line="$(grep -E "^[[:space:]]*${key}=" "$root/.env" | tail -n 1 || true)"
  [[ -n "$line" ]] || return 0
  line="${line#*=}"
  line="${line%$'\r'}"
  line="${line%\"}"; line="${line#\"}"
  line="${line%\'}"; line="${line#\'}"
  printf '%s' "$line"
}

db_password="${TREX_DB_PASSWORD:-$(env_value TREX_DB_PASSWORD)}"
db_name="${TREX_DB_NAME:-$(env_value TREX_DB_NAME)}"
db_user="${TREX_DB_USER:-$(env_value TREX_DB_USER)}"
db_name="${db_name:-trex}"
db_user="${db_user:-trex}"

if [[ -z "$db_password" ]]; then
  echo "TREX_DB_PASSWORD is not set. Export it or add it to .env (see .env.example)." >&2
  echo "The Compose database must also be running: docker compose up -d db" >&2
  exit 1
fi

# compose.yaml publishes PostgreSQL on 127.0.0.1:5433 for the host-run topology.
# Never echo this value.
export ConnectionStrings__Trex="Host=127.0.0.1;Port=5433;Database=${db_name};Username=${db_user};Password=${db_password}"

log="$(mktemp)"
api_pid=""
cleanup() {
  if [[ -n "$api_pid" ]] && kill -0 "$api_pid" 2>/dev/null; then
    # `dotnet run` hosts the app as a child process; stop both.
    pkill -TERM -P "$api_pid" 2>/dev/null || true
    kill "$api_pid" 2>/dev/null || true
    wait "$api_pid" 2>/dev/null || true
  fi
  rm -f "$log"
}
trap cleanup EXIT
trap 'exit 130' INT TERM

echo "Starting Trex.Api on http://127.0.0.1:8090 (host-api profile)..."
"$dotnet_bin" run --project src/Trex.Api --launch-profile host-api >"$log" 2>&1 &
api_pid=$!

healthy=0
# A cold `dotnet run` builds first, so allow up to 60s for the API to answer.
for _ in $(seq 1 60); do
  if curl --fail --silent --max-time 2 http://127.0.0.1:8090/health >/dev/null 2>&1; then
    healthy=1
    break
  fi
  if ! kill -0 "$api_pid" 2>/dev/null; then
    break
  fi
  sleep 1
done

if [[ "$healthy" != "1" ]]; then
  echo "Trex.Api did not become healthy at http://127.0.0.1:8090 within 60s." >&2
  echo "Last API output (credentials redacted):" >&2
  while IFS= read -r line; do
    printf '%s\n' "${line//$db_password/****}" >&2
  done < <(tail -n 20 "$log")
  exit 1
fi

echo "Trex.Api is healthy at http://127.0.0.1:8090 (loopback only). Press Ctrl-C to stop."
wait "$api_pid"
