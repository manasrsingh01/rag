# Source this after env.sh. The keys are kept in the macOS Keychain, one entry per library folder.
# With Rag__KeyStore=file they are files instead, for a Mac without a login keychain and for tests.
read_key() { # name
  if [ "${Rag__KeyStore:-keychain}" = file ]; then cat "$RAG_HOME/secrets/$1.key" 2>/dev/null
  else security find-generic-password -a "$RAG_HOME" -s "LocalRag $1 key" -w 2>/dev/null; fi
}
make_keys() {
  local name value file
  for name in services api cookies; do
    [ -n "$(read_key "$name")" ] && continue
    file="$RAG_HOME/secrets/$name.key"
    value=$(cat "$file" 2>/dev/null); [ -n "$value" ] || value=$(openssl rand -hex 32) # keeps a key from before the Keychain was used
    if [ "${Rag__KeyStore:-keychain}" = file ]; then printf '%s\n' "$value" > "$file"
    # Sent as input, because other programs can see command-line arguments.
    else printf 'add-generic-password -a "%s" -s "LocalRag %s key" -w "%s"\n' "$RAG_HOME" "$name" "$value" | security -i >/dev/null 2>&1; fi
    if [ "$(read_key "$name")" != "$value" ]; then
      echo "The macOS Keychain cannot be used. Unlock it in Keychain Access, or start with Rag__KeyStore=file to keep the keys in files." >&2; return 1
    fi
    if [ "${Rag__KeyStore:-keychain}" != file ]; then rm -f "$file"; [ "$name" != cookies ] || rm -rf "$RAG_HOME/secrets/cookies"; fi
  done
}
