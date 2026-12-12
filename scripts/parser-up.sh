#!/bin/bash
# Makes sure the isolated parser is running. Use --restart to replace it.
set -euo pipefail
source "$(dirname "$0")/env.sh"
IMAGE=localrag-parser:0.3.0
mkdir -p "$RAG_HOME/logs"; exec </dev/null >>"$RAG_HOME/logs/parser.log" 2>&1
mkdir -p "$LIMA_HOME/_config" && cp "$(dirname "$0")/../config/lima-override.yaml" "$LIMA_HOME/_config/override.yaml" # keeps the VM's ports on this Mac
docker version >/dev/null 2>&1 || colima start rag --vm-type vz --mount-type virtiofs --mount "$RAG_HOME/jobs:w" \
  --cpu 8 --memory 4 --disk 30 --activate=false --ssh-config=false
if [ "${1:-}" != "--restart" ] && [ -f "$RAG_HOME/jobs/parser.ready" ] \
  && [ "$(docker inspect -f '{{.State.Running}} {{.Config.Image}}' localrag-parser 2>/dev/null)" = "true $IMAGE" ]; then exit 0; fi
docker rm -f localrag-parser >/dev/null 2>&1 || true
rm -f "$RAG_HOME/jobs/parser.ready"
# No network, read-only filesystem, no privileges, and only the job folder mounted.
docker run -d --name localrag-parser --restart on-failure:5 --network none --read-only \
  --user 10001 --cap-drop ALL --security-opt no-new-privileges \
  --memory 3500m --memory-swap 3500m --cpus 8 -e OMP_NUM_THREADS=8 --pids-limit 256 \
  --tmpfs /tmp:rw,noexec,nosuid,size=600m --log-opt max-size=1m --log-opt max-file=2 \
  -v "$RAG_HOME/jobs:/jobs" "$IMAGE" >/dev/null
for _ in $(seq 120); do [ -f "$RAG_HOME/jobs/parser.ready" ] && exit 0; sleep 0.5; done
echo "the parser did not become ready"; exit 1
