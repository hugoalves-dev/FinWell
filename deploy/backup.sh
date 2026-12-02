#!/usr/bin/env bash
# Consistent, encrypted PostgreSQL backup shipped off-site.
#   Requires: docker, age, rclone. Reads deploy/.env.
#   Usage: deploy/backup.sh [label]
set -euo pipefail
cd "$(dirname "$0")"
set -a; source ./.env; set +a

: "${FINWELL_DB_URL:?FINWELL_DB_URL is required (postgresql://user:pass@host:port/finwell)}"
: "${BACKUP_AGE_RECIPIENT:?BACKUP_AGE_RECIPIENT is required (age public key)}"
: "${BACKUP_RCLONE_REMOTE:?BACKUP_RCLONE_REMOTE is required (e.g. b2:finwell-backups)}"
label="${1:-scheduled}"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
file="finwell-${stamp}-${label}.dump.age"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# pg_dump (custom format) reads a single consistent snapshot; the dump is encrypted before leaving the host.
docker run --rm --network finwell_backend -e PGCONNECT_TIMEOUT=10 postgres:17-alpine \
  pg_dump --format=custom --no-owner --dbname="$FINWELL_DB_URL" \
  | age -r "$BACKUP_AGE_RECIPIENT" > "$tmp/$file"

test -s "$tmp/$file"
rclone copyto "$tmp/$file" "$BACKUP_RCLONE_REMOTE/$file"
rclone delete --min-age "${BACKUP_RETENTION_DAYS:-30}d" "$BACKUP_RCLONE_REMOTE"
echo "Backup uploaded: $BACKUP_RCLONE_REMOTE/$file"
