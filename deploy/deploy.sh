#!/usr/bin/env bash
# Deploys the latest image on the VPS: pull → migrate (one-shot) → restart app → smoke test.
# The shared PostgreSQL container is never touched (--no-deps). Run from /docker/finwell.
# Rollback: FINWELL_IMAGE=ghcr.io/<owner>/finwell:sha-<previous> ./deploy.sh
set -euo pipefail
cd "$(dirname "$0")"

docker compose pull app
docker compose run --rm migrate
docker compose up -d --no-deps app
FINWELL_PORT="$(grep -E '^FINWELL_PORT=' .env | cut -d= -f2 || true)" ./smoke.sh
docker image prune -f >/dev/null
echo "Deployed $(docker inspect -f '{{.Config.Image}}' finwell-app)"
