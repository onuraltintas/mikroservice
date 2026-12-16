#!/usr/bin/env bash
# Publishes the result of one backup run for Prometheus (node-exporter textfile collector).
# systemd runs it after every backup, successful or not: ExecStopPost, with SERVICE_RESULT set.
# Holds only times, a size and counts; no names or contents of the backup.
set -euo pipefail
umask 022

container=${1:?Usage: eduivme-db-backup-metrics.sh <container>}
[[ "$container" =~ ^[A-Za-z0-9_.-]+$ ]] || { echo "Invalid container name" >&2; exit 2; }
backup_dir=${BACKUP_DIR:-/var/backups/eduivme-db/$container}
metrics_dir=${BACKUP_METRICS_DIR:-/var/lib/eduivme-metrics}
file="$metrics_dir/eduivme_backup_$container.prom"
now=$(date +%s)

old() { [[ -f "$file" ]] && sed -n "s/^$1{[^}]*} //p" "$file" | head -n 1 || true; }
success=$(old eduivme_backup_last_success_timestamp_seconds)
size=$(old eduivme_backup_last_size_bytes)
databases=$(old eduivme_backup_databases)
result=0
read -r state day count < "$backup_dir/last-status" || true
if [[ "${SERVICE_RESULT:-}" == success && "${state:-}" == ok ]]; then
  result=1 success=$now databases=$count
  size=$(du -sb "$backup_dir/daily/$day" | cut -f1)
fi

mkdir -p "$metrics_dir"
temporary=$(mktemp "$metrics_dir/.backup.XXXXXX")
trap 'rm -f "$temporary"' EXIT
{
  echo "eduivme_backup_last_run_timestamp_seconds{container=\"$container\"} $now"
  echo "eduivme_backup_last_result{container=\"$container\"} $result"
  [[ -z "$success" ]] || echo "eduivme_backup_last_success_timestamp_seconds{container=\"$container\"} $success"
  [[ -z "$size" ]] || echo "eduivme_backup_last_size_bytes{container=\"$container\"} $size"
  [[ -z "$databases" ]] || echo "eduivme_backup_databases{container=\"$container\"} $databases"
} > "$temporary"
chmod 644 "$temporary"
mv "$temporary" "$file"
