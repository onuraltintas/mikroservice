#!/bin/sh
# Curriculum release rehearsal (ADR-003, docs/CURRICULUM_CUTOVER_RUNBOOK.md section 0) on a copy of the last Koçluk backup.
# Usage: infrastructure/scripts/curriculum-rehearsal.sh <7-character commit id> [backup folder]
#
# Runs the whole release path for Koçluk's data in a throwaway PostgreSQL container on its own network:
#   restore coaching_db.dump -> capture what will move -> curriculum migrations -> curriculum-import and target-import
#   (twice: the second run must change nothing) -> Koçluk migrations -> checks -> rollback to the named migration -> checks.
# Never connects to the live database or containers. Prints and stores counts and states only, never record contents.
# The images for the commit must already be pulled (infrastructure/scripts/pull-release-images.sh <commit>).
# The report goes to /root/reports/<date>-curriculum-rehearsal/report.txt. Everything else (container, network, exported
# catalog files) is removed at the end; KEEP=1 keeps the container for a look and prints how to remove it.
set -eu
tag=${1:?Usage: curriculum-rehearsal.sh <7-character commit id> [backup folder]}
case "$tag" in *[!0-9a-f]*) echo "Tag must be a lowercase hexadecimal commit id" >&2; exit 2 ;; esac
[ "${#tag}" -eq 7 ] || { echo "Tag must be the 7-character commit id" >&2; exit 2; }
repo_dir=$(cd "$(dirname "$0")/../.." && pwd)
sql="$repo_dir/infrastructure/rehearsal/curriculum"
packs="$repo_dir/content-packs"
backup=${2:-$(ls -d /var/backups/eduivme-db/postgres/daily/*/ 2>/dev/null | sort | tail -n 1)}
[ -n "$backup" ] && [ -f "$backup/coaching_db.dump" ] || { echo "No coaching_db.dump in ${backup:-/var/backups/eduivme-db/postgres/daily}" >&2; exit 3; }
image_repo=$(sed -n 's/^PRODUCTION_IMAGE_REPOSITORY=//p' "${EDUIVME_DIR:-/opt/eduivme}/.env" | tr -d '"' | tail -n 1)
case "$image_repo" in ghcr.io/*) ;; *) echo "PRODUCTION_IMAGE_REPOSITORY in .env must point to ghcr.io" >&2; exit 3 ;; esac
for name in curriculum-service coaching-service; do
  docker image inspect "$image_repo/$name:$tag" >/dev/null 2>&1 || { echo "Image $image_repo/$name:$tag is not pulled (pull-release-images.sh $tag)" >&2; exit 3; }
done

stamp=$(date +%Y-%m-%d)
reports="/root/reports/$stamp-curriculum-rehearsal"
work=$(mktemp -d /root/curriculum-rehearsal.XXXXXX)
db=curriculum-rehearsal-db
net=curriculum-rehearsal-net
password=$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n')
mkdir -p "$reports"
report="$reports/report.txt"
: > "$report"
say() { echo "$*" | tee -a "$report"; }
cleanup() {
  rm -rf "$work"
  if [ "${KEEP:-0}" = 1 ]; then
    echo "KEEP=1: container $db is still running. Remove it with: docker rm -f -v $db && docker network rm $net" >&2
  else
    docker rm -f -v "$db" >/dev/null 2>&1 || true
    docker network rm "$net" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM
psql_in() { target=$1; shift; docker exec -i -e PGPASSWORD="$password" "$db" psql -X -q -v ON_ERROR_STOP=1 -U rehearsal -d "$target" "$@"; }
fail() { say "STOPPED: $*"; say "RESULT: FAILED"; exit 1; }

say "Curriculum rehearsal $stamp, images $tag, backup $(basename "$backup")"
say "Packs: curriculum-import export $(sha256sum "$packs/curriculum-import/v1/export.sql" | cut -c1-12), import $(sha256sum "$packs/curriculum-import/v1/import.sql" | cut -c1-12); target-import export $(sha256sum "$packs/target-import/v1/export.sql" | cut -c1-12), import $(sha256sum "$packs/target-import/v1/import.sql" | cut -c1-12)"
if [ -f "$backup/SHA256SUMS" ]; then
  (cd "$backup" && grep ' coaching_db.dump$' SHA256SUMS | sha256sum -c --status) || fail "coaching_db.dump does not match SHA256SUMS"
  say "OK   backup checksum"
fi

# 1. Throwaway database server and the restored copy.
docker network create --internal "$net" >/dev/null
docker run -d --rm --name "$db" --network "$net" -e POSTGRES_USER=rehearsal -e POSTGRES_PASSWORD="$password" \
  -e POSTGRES_DB=postgres postgres:16-alpine >/dev/null
i=0; until docker exec "$db" pg_isready -U rehearsal -d postgres >/dev/null 2>&1; do
  i=$((i + 1)); [ "$i" -lt 60 ] || fail "rehearsal database did not start"; sleep 1; done
sleep 2
psql_in postgres -c "CREATE DATABASE coaching_db" -c "CREATE ROLE curriculum LOGIN PASSWORD '$password'" -c "CREATE DATABASE curriculum OWNER curriculum" >/dev/null
docker exec -i -e PGPASSWORD="$password" "$db" pg_restore -U rehearsal -d coaching_db --no-owner --no-acl --exit-on-error < "$backup/coaching_db.dump" \
  || fail "restore of coaching_db.dump"
say "OK   restored coaching_db ($(psql_in coaching_db -Atc "SELECT count(*) FROM coaching.\"__ef_migrations_history\"") migrations applied in the backup)"
psql_in coaching_db -At -f - < "$sql/capture.sql" > "$work/capture.out" || fail "capture before the migrations"
tee -a "$report" < "$work/capture.out"

# 2. Curriculum database (runbook step 2 and 4).
docker run --rm --network "$net" -e ASPNETCORE_ENVIRONMENT=Production \
  -e "CURRICULUM_CONNECTION_STRING=Host=$db;Port=5432;Database=curriculum;Username=curriculum;Password=$password" \
  "$image_repo/curriculum-service:$tag" --migrate-only > "$work/curriculum-migrations.log" 2>&1 || { tail -n 5 "$work/curriculum-migrations.log" | tee -a "$report"; fail "curriculum migrations"; }
say "OK   curriculum migrations"

# 3. Transfers (runbook step 5), each twice.
transfer() { # pack, output file
  docker exec -i -e PGPASSWORD="$password" -e PGOPTIONS='-c default_transaction_read_only=on' "$db" \
    psql -X -qAt -v ON_ERROR_STOP=1 -U rehearsal -d coaching_db < "$packs/$1/v1/export.sql" > "$work/$1.json" || fail "$1 export"
  [ "$(wc -l < "$work/$1.json")" -eq 1 ] || fail "$1 export is not one line"
  for run in 1 2; do
    docker exec -i -e PGPASSWORD="$password" "$db" sh -c "cat > /tmp/$1.sql" < "$packs/$1/v1/import.sql"
    docker exec -i -e PGPASSWORD="$password" "$db" psql -X -qAt -v ON_ERROR_STOP=1 -U curriculum -d curriculum -f "/tmp/$1.sql" \
      < "$work/$1.json" > "$work/$1-$run.out" 2>&1 || { grep -E 'ERROR|exported' "$work/$1-$run.out" | sed 's/^.*NOTICE: *//' | tee -a "$report"; fail "$1 import run $run"; }
    grep -E 'exported|nothing changed|change set' "$work/$1-$run.out" | sed 's/^.*NOTICE: *//; s/^/     run '"$run"': /' >> "$report"
  done
  if [ "$1" = curriculum-import ]; then grep -q 'nothing changed' "$work/$1-2.out" || fail "$1 second run changed something"
  else ! grep 'exported' "$work/$1-2.out" | grep -qv ' 0 inserted, 0 updated' || fail "$1 second run changed something"; fi
  say "OK   $1 (second run changed nothing)"
}
transfer curriculum-import
transfer target-import
psql_in coaching_db -At -f - < "$sql/counts.sql" > "$work/counts.sql"
psql_in curriculum -At -f - < "$work/counts.sql" | tee -a "$report" > "$work/counts.out"
! grep -q '^FAIL' "$work/counts.out" || fail "the curriculum database holds fewer rows than Koçluk"
psql_in coaching_db -At -f - < "$sql/keys.sql" > "$work/keys.sql"
psql_in curriculum -At -f - < "$work/keys.sql" | psql_in coaching_db -c "COPY rehearsal.curriculum_keys FROM STDIN"
say "OK   $(psql_in coaching_db -Atc "SELECT count(*) FROM rehearsal.curriculum_keys") curriculum keys loaded for the id checks"

# 4. Koçluk migrations of the release (runbook step 6) and the checks of step 7 that need no running service.
coaching_migrate() {
  docker run --rm --network "$net" -e ASPNETCORE_ENVIRONMENT=Production \
    -e "ConnectionStrings__DefaultConnection=Host=$db;Port=5432;Database=coaching_db;Username=rehearsal;Password=$password" \
    "$image_repo/coaching-service:$tag" "$@" > "$work/coaching-migrations.log" 2>&1 || { tail -n 5 "$work/coaching-migrations.log" | tee -a "$report"; return 1; }
}
coaching_migrate --migrate-only || fail "Koçluk migrations"
say "OK   Koçluk migrations ($(psql_in coaching_db -Atc "SELECT count(*) FROM coaching.\"__ef_migrations_history\"") applied)"
psql_in coaching_db -At -f - < "$sql/check.sql" | tee -a "$report" > "$work/check.out"
tail -n 1 "$work/check.out" | grep -q '^REHEARSAL PASSED' || fail "checks after the Koçluk migrations"

# 5. Rollback (runbook "Geri alma"), then forward again so both directions are proven.
coaching_migrate --migrate-to 20261208100000_GoalTargetsWithoutCatalogLinks || fail "rollback migration"
psql_in coaching_db -At -f - < "$sql/rollback-check.sql" | tee -a "$report" > "$work/rollback.out"
tail -n 1 "$work/rollback.out" | grep -q '^ROLLBACK PASSED' || fail "checks after the rollback"
coaching_migrate --migrate-only || fail "Koçluk migrations after the rollback"
psql_in coaching_db -At -f - < "$sql/check.sql" > "$work/check2.out"
tail -n 1 "$work/check2.out" | grep -q '^REHEARSAL PASSED' || { cat "$work/check2.out" >> "$report"; fail "checks after migrating forward again"; }
say "OK   forward again after the rollback"
say "RESULT: PASSED"
