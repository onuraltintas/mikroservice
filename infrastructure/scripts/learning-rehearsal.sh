#!/bin/sh
# maxöğren release rehearsal (ADR-004 L3.4, docs/LEARNING_RELEASE_RUNBOOK.md) with the images of one commit.
# Usage: infrastructure/scripts/learning-rehearsal.sh <7-character commit id>
#
# On its own network, never touching the live database or containers:
#   throwaway PostgreSQL -> learning migrations (twice: the second run must change nothing) -> schema check
#   -> the student app image answers /health/live, serves index.html with its security headers and opens a deep link.
# The images must already be pulled (infrastructure/scripts/pull-release-images.sh <commit>). Everything is removed at the
# end; KEEP=1 keeps the containers for a look and prints how to remove them. The report goes to
# /root/reports/<date>-learning-rehearsal/report.txt.
set -eu
tag=${1:?Usage: learning-rehearsal.sh <7-character commit id>}
case "$tag" in *[!0-9a-f]*) echo "Tag must be a lowercase hexadecimal commit id" >&2; exit 2 ;; esac
[ "${#tag}" -eq 7 ] || { echo "Tag must be the 7-character commit id" >&2; exit 2; }
image_repo=$(sed -n 's/^PRODUCTION_IMAGE_REPOSITORY=//p' "${EDUIVME_DIR:-/opt/eduivme}/.env" | tr -d '"' | tail -n 1)
case "$image_repo" in ghcr.io/*) ;; *) echo "PRODUCTION_IMAGE_REPOSITORY in .env must point to ghcr.io" >&2; exit 3 ;; esac
for name in learning-service maxogren; do
  docker image inspect "$image_repo/$name:$tag" >/dev/null 2>&1 || { echo "Image $image_repo/$name:$tag is not pulled (pull-release-images.sh $tag)" >&2; exit 3; }
done

reports="/root/reports/$(date +%Y-%m-%d)-learning-rehearsal"
mkdir -p "$reports"
report="$reports/report.txt"
net=learning-rehearsal-net
db=learning-rehearsal-db
app=learning-rehearsal-app
password=$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n')
connection="Host=$db;Database=learning;Username=learning;Password=$password"

cleanup() {
  if [ "${KEEP:-0}" = 1 ]; then
    echo "Kept: docker rm -f -v $db $app && docker network rm $net"
  else
    docker rm -f -v "$db" "$app" >/dev/null 2>&1 || true
    docker network rm "$net" >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT
status=0
check() { if eval "$2"; then echo "PASS $1" | tee -a "$report"; else echo "FAIL $1" | tee -a "$report"; status=1; fi; }
: > "$report"
echo "maxöğren rehearsal, images $tag, $(date -u +%Y-%m-%dT%H:%MZ)" >> "$report"

docker network create "$net" >/dev/null
docker run -d --name "$db" --network "$net" -e POSTGRES_DB=learning -e POSTGRES_USER=learning -e POSTGRES_PASSWORD="$password" postgres:16-alpine >/dev/null
for _ in $(seq 1 30); do docker exec "$db" pg_isready -U learning -d learning >/dev/null 2>&1 && break; sleep 2; done

migrate() { docker run --rm --network "$net" -e ASPNETCORE_ENVIRONMENT=Production -e LEARNING_CONNECTION_STRING="$connection" \
  "$image_repo/learning-service:$tag" --migrate-only >/dev/null 2>&1; }
check "learning migrations run on an empty database" migrate
count() { docker exec "$db" psql -U learning -d learning -tAc "select count(*) from information_schema.tables where table_schema='learning'" | tr -d ' '; }
first=$(count)
check "the learning schema has tables ($first)" '[ "${first:-0}" -gt 5 ]'
check "a second migration run changes nothing" 'migrate && [ "$(count)" = "$first" ]'
applied=$(docker exec "$db" psql -U learning -d learning -tAc 'select count(*) from learning."__EFMigrationsHistory"' 2>/dev/null | tr -d ' ' || echo 0)
echo "migrations applied: $applied" >> "$report"

docker run -d --name "$app" --network "$net" "$image_repo/maxogren:$tag" >/dev/null
for _ in $(seq 1 20); do docker run --rm --network "$net" curlimages/curl:8.11.1 -fsS "http://$app:8080/health/live" >/dev/null 2>&1 && break; sleep 2; done
curl_app() { docker run --rm --network "$net" curlimages/curl:8.11.1 -sS "$@"; }
check "the student app answers /health/live" 'curl_app -f "http://$app:8080/health/live" >/dev/null'
headers=$(curl_app -D - -o /dev/null "http://$app:8080/")
check "index.html carries the Content-Security-Policy" 'echo "$headers" | grep -qi "^content-security-policy:"'
check "index.html is not cached" 'echo "$headers" | grep -qi "^cache-control: no-cache"'
check "a deep link (/odevlerim) opens the app" 'curl_app -f "http://$app:8080/odevlerim" | grep -q "<mo-root"'

[ "$status" -eq 0 ] && echo "PASS: rehearsal for $tag" | tee -a "$report" || echo "FAIL: do not release $tag" | tee -a "$report" >&2
echo "Report: $report"
exit "$status"
