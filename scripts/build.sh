#!/bin/bash
# Builds the application and the parser image. The first image build downloads about 1 GB.
set -euo pipefail
cd "$(dirname "$0")/.."; source scripts/env.sh
for p in Worker Cli Api; do dotnet publish "src/$p" -c Release -o "$RAG_HOME/app" -p:RestoreLockedMode=true -v q --nologo; done
mkdir -p "$LIMA_HOME/_config" && cp config/lima-override.yaml "$LIMA_HOME/_config/override.yaml" # keeps the VM's ports on this Mac
docker version >/dev/null 2>&1 || colima start rag --vm-type vz --mount-type virtiofs --mount "$RAG_HOME/jobs:w" --cpu 8 --memory 4 --disk 30 --activate=false --ssh-config=false
docker build -q -t localrag-parser:0.3.0 parser
# Started here, the VM can reach the internet. The app starts it again inside the sandbox when needed.
./scripts/parser-down.sh
