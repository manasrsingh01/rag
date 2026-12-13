#!/bin/bash
# Sets up LocalRag with one command: checks this Mac, downloads tools and models, builds, and starts. Safe to run again.
set -euo pipefail
cd "$(dirname "$0")"; source scripts/env.sh
[ "$(uname -s)-$(uname -m)" = Darwin-arm64 ] || { echo "LocalRag needs a Mac with Apple Silicon." >&2; exit 1; }
memory=$(($(sysctl -n hw.memsize) / 1073741824)); [ "$memory" -ge 24 ] || echo "Note: this Mac has $memory GB of memory. LocalRag was only tested with 24 GB, and may be slow."
free=$(($(df -k "$HOME" | awk 'END{print $4}') / 1048576)); if [ ! -d "$RAG_HOME/models" ] && [ "$free" -lt 25 ]; then echo "LocalRag needs about 25 GB of free disk space. This Mac has $free GB." >&2; exit 1; fi
fdesetup status 2>/dev/null | grep -q "FileVault is On" || echo "Note: FileVault is off, so anyone with this Mac's disk could read your library. You can turn it on in System Settings > Privacy & Security."
new=0; [ -e "$RAG_HOME/rag.db" ] || new=1
echo "1 of 3  Tools and models (about 7 GB the first time)"; ./scripts/install-tools.sh
echo "2 of 3  Building"; ./rag stop >/dev/null 2>&1 || true; ./scripts/build.sh
if [ "$new" = 1 ] && [ -t 0 ]; then
  echo "Time Machine can copy your library to its backup disk. Documents you delete would stay in those backups until they expire."
  read -r -p "Leave the library out of Time Machine? './rag backup' makes encrypted backups instead. [Y/n] " answer
  case $answer in [nN]*) ;; *) tmutil addexclusion "$RAG_HOME" && echo "Left out of Time Machine." ;; esac
fi
echo "3 of 3  Starting"; ./rag start
echo; echo "Ready. Open LocalRag with: ./rag open"
