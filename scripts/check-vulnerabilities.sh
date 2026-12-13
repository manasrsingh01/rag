#!/bin/bash
# Compares every .NET and Python package with public lists of known vulnerabilities.
# Needs the internet. Sends package names and versions, nothing about your library.
set -euo pipefail
cd "$(dirname "$0")/.."; [ -n "${GITHUB_ACTIONS:-}" ] || source scripts/env.sh
fail=0; list=$(mktemp); trap 'rm -f "$list"' EXIT
for p in src/Api src/Worker src/Cli tests/LocalRag.Tests; do
  dotnet restore "$p" -v q --nologo >/dev/null
  found=$(dotnet list "$p" package --vulnerable --include-transitive --format json)
  if echo "$found" | grep -q '"severity"'; then echo "FAIL  $p"; echo "$found" | grep -E '"id"|"severity"|"advisoryurl"'; fail=1; else echo "ok    $p"; fi
done
(cd parser && uv export -q --frozen --no-dev --no-emit-project --format requirements-txt -o "$list")
uvx -q --exclude-newer 2026-12-05 pip-audit -r "$list" --require-hashes --disable-pip && echo "ok    parser" || fail=1
exit $fail
