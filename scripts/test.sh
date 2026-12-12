#!/bin/bash
# Runs all .NET tests. The VM is started outside the sandbox, because the test image may need downloading once.
set -euo pipefail
cd "$(dirname "$0")/.."; source scripts/env.sh
mkdir -p "$RAG_HOME/run"; touch "$RAG_HOME/run/vm-in-use"; trap 'rm -f "$RAG_HOME/run/vm-in-use"' EXIT # keeps the app from stopping the VM
export TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE=/var/run/docker.sock
docker image inspect qdrant/qdrant:v1.20.3 >/dev/null 2>&1 || { ./scripts/parser-down.sh; ./scripts/parser-up.sh; docker pull -q qdrant/qdrant:v1.20.3; }
docker version >/dev/null 2>&1 || ./scripts/parser-up.sh
uv run -q --no-project --python 3.13 --exclude-newer 2026-12-05 --with pytest pytest -q -p no:cacheprovider -c parser/pyproject.toml parser/tests
dotnet run --project tests/LocalRag.Tests "$@"
