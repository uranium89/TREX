#!/usr/bin/env bash
# Repeatable TREX load/soak harness. Uses Docker for a disposable PostgreSQL container and
# an in-process API; it never contacts a model provider or an assessment target.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
profile="${1:-smoke}"
shift || true

dotnet run --project "$root/tools/Trex.LoadRunner" --configuration Release -- \
  --profile "$profile" \
  --output "$root/artifacts/load" \
  "$@"
