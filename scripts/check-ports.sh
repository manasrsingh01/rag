#!/bin/bash
# Checks that no local service answers without the key, or allows requests from web pages. Run while LocalRag is running.
fail=0
# The parser's virtual machine must not open ports to other computers either.
for p in $(lsof -nP -iTCP -sTCP:LISTEN | awk '$1 ~ /^limactl/ {print $9}' | sort -u); do
  case $p in 127.0.0.1:*) echo "ok virtual machine, $p" ;; *) echo "FAIL virtual machine: $p is reachable from other computers"; fail=1 ;; esac
done
for p in $(lsof -nP -iTCP -sTCP:LISTEN | awk '$1 ~ /^(llama-ser|qdrant|LocalRag)/ {print $9}' | sort -u); do
  case $p in 127.0.0.1:*) ;; *) echo "FAIL $p is reachable from other computers"; fail=1 ;; esac
  port=${p##*:}; [ "$port" = 6334 ] && continue # gRPC; same key as 6333
  path=/tokenize; method=POST; [ "$port" = 6333 ] && { path=/collections; method=GET; }
  [ "$port" = 5210 ] && { path=/api/v1/collections; method=GET; }
  for origin in "" "https://example.com"; do
    # Qdrant allows web pages to call it, but refuses them without the key, which no page has.
    out=$(curl -s -m 20 -D - -o /dev/null ${origin:+-H "Origin: $origin"} -H 'Content-Type: application/json' -X $method "http://127.0.0.1:$port$path" $([ $method = POST ] && echo -d {\"content\":\"x\",\"model\":\"embed\"}))
    code=$(echo "$out" | awk 'NR==1{print $2}'); cors=$(echo "$out" | grep -ic "access-control-allow-origin: \(https://example.com\|\*\)")
    if [[ $code =~ ^(401|403)$ ]] && { [ "$cors" = 0 ] || [ "$port" = 6333 ]; }; then r=ok
    # The shared answering server has no key: any program on this Mac can use the model. It must still refuse web pages and keep prompts private.
    elif [ "$port" = 8795 ] && [ "$cors" = 0 ] && [ "$(curl -s -m 5 -o /dev/null -w '%{http_code}' http://127.0.0.1:8795/slots)" != 200 ]; then r="no key (shared)"
    else r=FAIL; fail=1; fi
    echo "$r port $port, ${origin:-local program}: status $code$([ "$cors" != 0 ] && echo ', allows web pages')"
  done
done
exit $fail
