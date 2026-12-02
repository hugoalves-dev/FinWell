#!/usr/bin/env bash
# Post-deploy / post-restore smoke test against the local port (bypasses Cloudflare).
set -euo pipefail
port="${FINWELL_PORT:-18190}"
port="${port:-18190}"
for _ in $(seq 1 30); do
  if curl -fs "http://127.0.0.1:${port}/healthz" >/dev/null 2>&1; then break; fi
  sleep 2
done
curl -fsS "http://127.0.0.1:${port}/healthz"
echo
# The SPA shell must be served and API routes must not fall back to it.
curl -fsS "http://127.0.0.1:${port}/" | grep -q "<title>FinWell</title>"
code="$(curl -s -o /dev/null -w '%{http_code}' "http://127.0.0.1:${port}/api/v1/nao-existe")"
[ "$code" = "401" ] || [ "$code" = "404" ] || { echo "unexpected status for unknown API route: $code"; exit 1; }
echo "Smoke test OK"
