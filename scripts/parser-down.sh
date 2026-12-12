#!/bin/bash
# Stops the parser and its virtual machine, which frees their memory. With --idle, only if no test is using them.
set -uo pipefail
source "$(dirname "$0")/env.sh"
mkdir -p "$RAG_HOME/logs"; exec </dev/null >>"$RAG_HOME/logs/parser.log" 2>&1
[ "${1:-}" = --idle ] && [ -n "$(find "$RAG_HOME/run/vm-in-use" -mmin -30 2>/dev/null)" ] && exit 75
rm -f "$RAG_HOME/jobs/parser.ready"
docker rm -f localrag-parser; colima stop rag
