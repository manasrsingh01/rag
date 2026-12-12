#!/bin/bash
# Installs pinned, checksum-verified tools and models into $RAG_HOME. No password needed. Downloads about 7 GB.
# To uninstall everything, including your library: ./rag stop, then delete $RAG_HOME and ~/.localrag
set -euo pipefail
source "$(dirname "$0")/env.sh"
mkdir -p "$RAG_HOME"/{models,jobs,bin/qdrant-1.20.3} "$RAG_TOOLS"/{bin,downloads,dotnet,lima,docker,llama} "$COLIMA_HOME" "$LIMA_HOME" "$DOCKER_CONFIG"
chmod 700 "$RAG_HOME" "$HOME/.localrag"
get() { # name url algorithm checksum
  local f="$RAG_TOOLS/downloads/$1"
  if [ ! -f "$f" ]; then curl -fsSL --retry 5 -o "$f.part" "$2"
    echo "$4  $f.part" | shasum -a "$3" -c - >/dev/null || { echo "CHECKSUM MISMATCH: $1" >&2; rm -f "$f.part"; exit 1; }
    mv "$f.part" "$f"; fi
  echo "verified $1"
}
GH=https://github.com
get dotnet.tgz https://builds.dotnet.microsoft.com/dotnet/Sdk/11.0.101/dotnet-sdk-11.0.101-osx-arm64.tar.gz 512 17157f56307df0688f6c9fc0d1ef7904288b7c61b61a05c7cd046056aa22ba6421ab4b2f8dd9ad5baba7a4292e80f4a92e0f028c6c57b62d6853d285b5fdfbd1
get colima $GH/abiosoft/colima/releases/download/v0.10.3/colima-Darwin-arm64 256 980ad8bf61a4ca370243f4cb41401a61276dcd2c2502bee7b9b86f9250169f34
get lima.tgz $GH/lima-vm/lima/releases/download/v2.3.0/lima-2.3.0-Darwin-arm64.tar.gz 256 b7af444bd8f91d3c307477e562f2cf3bd7595d62b9429185e4fa841563578cfc
get uv.tgz $GH/astral-sh/uv/releases/download/0.13.13/uv-aarch64-apple-darwin.tar.gz 256 9e859ab62a9ad9a37ad8f33bb6982fd1529f1d6cd166355b77eb30fec703a5e5
get llama.tgz $GH/ggml-org/llama.cpp/releases/download/b13023/llama-b13023-bin-macos-arm64.tar.gz 256 aa01858e84cb7fd320f0f99283acdccc39e715d3b49c3fc3c93649bfb1ed76a4
# Docker publishes no checksum for this file. This one was recorded from the first HTTPS download.
get docker.tgz https://download.docker.com/mac/static/stable/aarch64/docker-29.10.1.tgz 256 c4fc3a3afe720b76a23d499a8f43d5b9774a09f7b85f1af75d9005b32a7b2cf4
cd "$RAG_TOOLS/downloads"
[ -x "$DOTNET_ROOT/dotnet" ] || tar -xzf dotnet.tgz -C "$DOTNET_ROOT"
install -m 755 colima "$RAG_TOOLS/bin/colima"
tar -xzf lima.tgz -C "$RAG_TOOLS/lima"
tar -xzf uv.tgz --strip-components 1 -C "$RAG_TOOLS/bin"
tar -xzf llama.tgz --strip-components 1 -C "$RAG_TOOLS/llama"
tar -xzf docker.tgz --strip-components 1 -C "$RAG_TOOLS/docker"

get qdrant.tgz $GH/qdrant/qdrant/releases/download/v1.20.3/qdrant-aarch64-apple-darwin.tar.gz 256 aa68b0cfeb32a042b12af06de72f30c550e3407c851156693b0edd64b9db9729
[ -x "$RAG_HOME/bin/qdrant-1.20.3/qdrant" ] || tar -xzf qdrant.tgz -C "$RAG_HOME/bin/qdrant-1.20.3"
model() { # name url checksum. An interrupted download continues where it stopped.
  local f="$RAG_HOME/models/$1"
  [ -f "$f" ] || { curl -fL --retry 5 -C - -o "$f.part" "$2"; echo "$3  $f.part" | shasum -a 256 -c - >/dev/null || { echo "CHECKSUM MISMATCH: $1" >&2; rm -f "$f.part"; exit 1; }; mv "$f.part" "$f"; }
  echo "installed $1"
}
HF=https://huggingface.co
model bge-m3-q8_0.gguf $HF/ggml-org/bge-m3-Q8_0-GGUF/resolve/9eba04c5d75ba5a1595e45de734d36bef4e5cb98/bge-m3-q8_0.gguf aa473d51f451a22f0fcf39ba3330c14bed38a385712b1113440f69df4047a173
model Qwen3.5-9B-Q4_K_M.gguf $HF/unsloth/Qwen3.5-9B-GGUF/resolve/3885219b6810b007914f3a7950a8d1b469d598a5/Qwen3.5-9B-Q4_K_M.gguf 03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8
model qwen3-reranker-0.6b-q8_0.gguf $HF/ggml-org/Qwen3-Reranker-0.6B-Q8_0-GGUF/resolve/a02f48bb4f057028298c21fa033da2b30d7742d5/qwen3-reranker-0.6b-q8_0.gguf 22c9979ce4fbcdc5acdc310c6641c32797eff1aa980b8f7a2db8a8ea23429a48
# Candidates, only needed to compare embedding models and rerankers.
if [ "${1:-}" = "--candidates" ]; then
  model Qwen3-Embedding-0.6B-Q8_0.gguf $HF/Qwen/Qwen3-Embedding-0.6B-GGUF/resolve/370f27d7550e0def9b39c1f16d3fbaa13aa67728/Qwen3-Embedding-0.6B-Q8_0.gguf 06507c7b42688469c4e7298b0a1e16deff06caf291cf0a5b278c308249c3e439
  model Qwen3-Embedding-4B-Q4_K_M.gguf $HF/Qwen/Qwen3-Embedding-4B-GGUF/resolve/f4602530db1d980e16da9d7d3a70294cf5c190be/Qwen3-Embedding-4B-Q4_K_M.gguf 2b0cf8f17b4c723c27303015383c27ec4bf2d8314bb677d05e920dd70bb0f16b
  model bge-reranker-v2-m3-Q8_0.gguf $HF/gpustack/bge-reranker-v2-m3-GGUF/resolve/3093af03b1a635e67b084b1d8c03c5f5e020fd05/bge-reranker-v2-m3-Q8_0.gguf a43c7c9b11a4c1517e5bf95151960e1621d1b72f7a493364b01e386cf1aaa1d3
fi
