# Source this to use the project's private tools. Nothing is installed system-wide.
export RAG_HOME="${RAG_HOME:-$HOME/Library/Application Support/LocalRag}"
export RAG_TOOLS="$RAG_HOME/tools"
export DOTNET_ROOT="$RAG_TOOLS/dotnet"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_GENERATE_ASPNET_CERTIFICATE=false
export NUGET_PACKAGES="$RAG_TOOLS/nuget" UV_CACHE_DIR="$RAG_TOOLS/uv-cache"
# Separate from any other Colima or Docker setup. Short path: Unix socket paths are limited to 104 characters.
export COLIMA_HOME="$HOME/.localrag/colima" LIMA_HOME="$HOME/.localrag/lima"
export DOCKER_CONFIG="$RAG_HOME/docker-config" DOCKER_HOST="unix://$COLIMA_HOME/rag/docker.sock"
export PATH="$RAG_TOOLS/bin:$DOTNET_ROOT:$RAG_TOOLS/lima/bin:$RAG_TOOLS/docker:$RAG_TOOLS/llama:$RAG_HOME/bin/qdrant-1.20.3:$PATH"
