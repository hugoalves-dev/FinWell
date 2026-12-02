#!/usr/bin/env bash
# Restores an encrypted backup into a database on the shared postgres (use a scratch DB to test restores).
#   Usage: ./restore.sh <remote-file> <age-identity-file> <target-db>
set -euo pipefail
remote="${1:?remote file}"; identity="${2:?age identity file}"; target="${3:?target database}"
cd "$(dirname "$0")"
set -a; source ./.env; set +a
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
rclone copyto "$BACKUP_RCLONE_REMOTE/$remote" "$tmp/backup.age"
age -d -i "$identity" "$tmp/backup.age" > "$tmp/backup.dump"
docker run --rm --network finwell_net -e PGPASSWORD="$DB_PASSWORD" -v "$tmp:/b:ro" postgres:18-alpine \
  pg_restore --clean --if-exists --no-owner --exit-on-error -h postgres -U "${DB_USERNAME:-finwell}" -d "$target" /b/backup.dump
echo "Restore finished. Run ./smoke.sh against an app pointed at '$target'."
