#!/usr/bin/env bash
# Consistent, encrypted backup of the FinWell database shipped off-site.
#   Requires: docker, age, rclone. Reads /docker/finwell/.env. Usage: ./backup.sh [label]
set -euo pipefail
cd "$(dirname "$0")"
set -a; source ./.env; set +a

: "${DB_PASSWORD:?DB_PASSWORD is required}"
: "${BACKUP_AGE_RECIPIENT:?BACKUP_AGE_RECIPIENT is required (age public key)}"
: "${BACKUP_RCLONE_REMOTE:?BACKUP_RCLONE_REMOTE is required (e.g. b2:finwell-backups)}"
label="${1:-scheduled}"
file="finwell-$(date -u +%Y%m%dT%H%M%SZ)-${label}.dump.age"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# pg_dump (custom format) reads one consistent snapshot; the dump is encrypted before leaving the host.
docker run --rm --network finwell_net -e PGPASSWORD="$DB_PASSWORD" postgres:18-alpine \
  pg_dump --format=custom --no-owner -h postgres -U "${DB_USERNAME:-finwell}" "${DB_NAME:-finwell}" \
  | age -r "$BACKUP_AGE_RECIPIENT" > "$tmp/$file"

test -s "$tmp/$file"
rclone copyto "$tmp/$file" "$BACKUP_RCLONE_REMOTE/$file"
rclone delete --min-age "${BACKUP_RETENTION_DAYS:-30}d" "$BACKUP_RCLONE_REMOTE"
echo "Backup uploaded: $BACKUP_RCLONE_REMOTE/$file"
