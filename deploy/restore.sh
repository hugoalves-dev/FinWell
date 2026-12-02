#!/usr/bin/env bash
# Restores an encrypted backup into a database (use a scratch database to test restores).
#   Usage: deploy/restore.sh <remote-file> <age-identity-file> <target-connection-uri>
set -euo pipefail
remote="${1:?remote file}"; identity="${2:?age identity file}"; target="${3:?postgresql://user:pass@host:port/db}"
cd "$(dirname "$0")"
set -a; source ./.env; set +a
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
rclone copyto "$BACKUP_RCLONE_REMOTE/$remote" "$tmp/backup.age"
age -d -i "$identity" "$tmp/backup.age" > "$tmp/backup.dump"
docker run --rm -i --network finwell_backend -v "$tmp:/b:ro" postgres:17-alpine \
  pg_restore --clean --if-exists --no-owner --exit-on-error --dbname="$target" /b/backup.dump
echo "Restore finished. Run the smoke test: deploy/smoke.sh"
