#!/usr/bin/env bash
# Deploys a new image: backup → migrate (one-shot) → restart app → smoke test.
# Rollback: redeploy the previous image tag. Migrations must stay backward compatible
# with the previous release (expand/contract), otherwise restore the pre-deploy backup.
#   Usage: deploy/deploy.sh <image-tag>
set -euo pipefail
cd "$(dirname "$0")"
tag="${1:?image tag}"
image_repo="$(grep -E '^FINWELL_IMAGE=' .env | cut -d= -f2 | cut -d: -f1)"
previous="$(grep -E '^FINWELL_IMAGE=' .env | cut -d= -f2)"
export FINWELL_IMAGE="${image_repo}:${tag}"

docker pull "$FINWELL_IMAGE"
./backup.sh "pre-deploy-${tag}"
docker compose --env-file .env --profile prod run --rm migrate
docker compose --env-file .env --profile prod up -d app cloudflared
if ! ./smoke.sh; then
  echo "Smoke test failed; rolling back app to ${previous}" >&2
  FINWELL_IMAGE="$previous" docker compose --env-file .env --profile prod up -d app
  exit 1
fi
sed -i "s|^FINWELL_IMAGE=.*|FINWELL_IMAGE=${FINWELL_IMAGE}|" .env
echo "Deployed ${FINWELL_IMAGE}"
