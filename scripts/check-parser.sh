#!/bin/bash
# Compares the parser's results with saved ones for every file type. Run it after changing the parser or its libraries.
# With --update, saves the new results. Check every difference before keeping them.
set -euo pipefail
cd "$(dirname "$0")/.."; source scripts/env.sh
mkdir -p "$RAG_HOME/run"; touch "$RAG_HOME/run/vm-in-use"; trap 'rm -f "$RAG_HOME/run/vm-in-use"' EXIT # keeps the app from stopping the VM
./scripts/parser-up.sh
[ "${1:-}" = --update ] && export UPDATE=1
GOLDEN=parser/tests/golden uv run -q --no-project --python 3.13 --exclude-newer 2026-12-05 --with jsonschema python parser/tests/drive.py parser/tests/golden/files/*
