#!/bin/sh
# Pulls the production images that GitHub Actions made for one commit on main (decision 30.10.2026: the server no
# longer compiles images). Usage: infrastructure/scripts/pull-release-images.sh <7-character commit id>
# Needs a one-time `docker login ghcr.io` with a read:packages token and PRODUCTION_IMAGE_REPOSITORY in .env pointing
# to ghcr.io/<owner>/eduivme. Prints each image id and the commit it was made from; changes no running container.
# Decision 23.12.2026: each image has its own tag variable (identity-service -> IDENTITY_SERVICE_TAG, falling back to
# RELEASE_TAG). Name services after the commit id to pull only those: pull-release-images.sh <commit> maxkampus staff-portal
set -eu
tag=${1:?Usage: pull-release-images.sh <7-character commit id> [service ...]}
shift
case "$tag" in *[!0-9a-f]*) echo "Tag must be a lowercase hexadecimal commit id" >&2; exit 2 ;; esac
[ "${#tag}" -eq 7 ] || { echo "Tag must be the 7-character commit id" >&2; exit 2; }
# Rehearsal 15.11.2026: a copy of the stack lives in another folder under another project name. EDUIVME_DIR and
# EDUIVME_PROJECT point the script at it; without them it works on the production folder as before.
cd "${EDUIVME_DIR:-/opt/eduivme}"
repo=$(sed -n 's/^PRODUCTION_IMAGE_REPOSITORY=//p' .env | tr -d '"' | tail -n 1)
case "$repo" in ghcr.io/*) ;; *) echo "PRODUCTION_IMAGE_REPOSITORY in .env must point to ghcr.io" >&2; exit 3 ;; esac
extra=""
services="identity-service curriculum-service coaching-service speed-reading-service notification-service billing-service site-service api-gateway speed-reading-frontend admin-panel staff-portal maxkampus"
# Kurs Yönetimi (19.11.2026) runs only where its database is configured; until then its image is not pulled.
# The curriculum service (ADR-003 A5, 09.12.2026) is part of every stack: Koçluk reads the curriculum and the targets from it.
grep -q '^CURRICULUM_CONNECTION_STRING=' .env || { echo "Koçluk needs the curriculum service: set CURRICULUM_CONNECTION_STRING in .env (docs/CURRICULUM_CUTOVER_RUNBOOK.md)" >&2; exit 3; }
overlays="-f docker-compose.yml -f docker-compose.production.yml -f docker-compose.curriculum.production.yml -f docker-compose.production.litespeed.yml -f docker-compose.billing.production.yml"
if grep -q '^COURSE_MANAGEMENT_CONNECTION_STRING=' .env; then
  services="$services course-management-service"
  overlays="$overlays -f docker-compose.course-management.production.yml"
fi
# The shared payment service (28.11.2026) runs where its database is configured; Site Takip needs it.
if grep -q '^PAYMENT_CONNECTION_STRING=' .env; then
  services="$services payment-service"
  overlays="$overlays -f docker-compose.payment.production.yml"
fi
# OnAl Site Takip (28.11.2026) likewise runs only where its database is configured.
if grep -q '^SITE_MANAGEMENT_CONNECTION_STRING=' .env; then
  grep -q '^PAYMENT_CONNECTION_STRING=' .env || { echo "Site Takip needs the payment service: set PAYMENT_CONNECTION_STRING in .env" >&2; exit 3; }
  services="$services site-management-service site-management-web"
  overlays="$overlays -f docker-compose.site-management.production.yml"
fi
# İçerik Stüdyosu (ADR-002, docs/CONTENT_RELEASE_RUNBOOK.md) runs where its database is configured; it needs the
# curriculum service (always present) and its own media disk, sandbox host and keys.
if grep -q '^CONTENT_CONNECTION_STRING=' .env; then
  for key in CONTENT_MEDIA_PATH CONTENT_MINIO_PASSWORD CONTENT_SANDBOX_HOST CONTENT_SANDBOX_KEY; do
    grep -q "^$key=." .env || { echo "The content service needs $key in .env (docs/CONTENT_RELEASE_RUNBOOK.md)" >&2; exit 3; }
  done
  services="$services content-service content-worker"
  overlays="$overlays -f docker-compose.content.production.yml"
  extra="content-minio"
fi
# maxöğren (ADR-004 L3.4, docs/LEARNING_RELEASE_RUNBOOK.md) runs where its database is configured; it reads the published
# content, so the content service must be configured too.
if grep -q '^LEARNING_CONNECTION_STRING=' .env; then
  grep -q '^CONTENT_CONNECTION_STRING=' .env || { echo "maxöğren needs the content service: set CONTENT_CONNECTION_STRING in .env (docs/CONTENT_RELEASE_RUNBOOK.md)" >&2; exit 3; }
  services="$services learning-service maxogren"
  overlays="$overlays -f docker-compose.learning.production.yml"
fi
# Yapay zekâ servisi (ADR-005, docs/AI_RELEASE_RUNBOOK.md) runs where its database is configured; provider keys are
# encrypted with AI_KEY_ENCRYPTION_KEY, so it must be there before the first start and never change afterwards.
if grep -q '^AI_CONNECTION_STRING=' .env; then
  grep -q '^AI_KEY_ENCRYPTION_KEY=.' .env || { echo "The AI service needs AI_KEY_ENCRYPTION_KEY in .env (docs/AI_RELEASE_RUNBOOK.md)" >&2; exit 3; }
  services="$services ai-service"
  overlays="$overlays -f docker-compose.ai.production.yml"
fi
# Only the named services, each of which must be part of this stack. Third-party images (extra) go with a full pull.
if [ "$#" -gt 0 ]; then
  for want in "$@"; do
    case " $services " in *" $want "*) ;; *) echo "Not an image of this stack: $want" >&2; exit 2 ;; esac
  done
  services="$*"
  extra=""
fi
# The per-image tag variables in .env would win over RELEASE_TAG, so each pulled image's variable is set to the tag.
tags="RELEASE_TAG=$tag"
for name in $services; do
  tags="$tags $(printf '%s' "$name" | tr 'a-z-' 'A-Z_')_TAG=$tag"
done
# shellcheck disable=SC2086
env $tags docker compose --env-file .env -p "${EDUIVME_PROJECT:-eduivme-production}" $overlays pull --quiet $services
# Images that do not come from this repository (no commit label to check), pulled with the release.
if [ -n "${extra:-}" ]; then
  # shellcheck disable=SC2086
  env $tags docker compose --env-file .env -p "${EDUIVME_PROJECT:-eduivme-production}" $overlays pull --quiet $extra
  echo "OK $extra (pulled; not built here)"
fi
status=0
for name in $services; do
  image="$repo/$name:$tag"
  if ! revision=$(docker image inspect "$image" --format '{{index .Config.Labels "org.opencontainers.image.revision"}}' 2>/dev/null); then
    echo "MISSING $image" >&2; status=1; continue
  fi
  case "$revision" in "$tag"*) ;; *) echo "WRONG COMMIT $image ($revision)" >&2; status=1; continue ;; esac
  echo "OK $image $(docker image inspect "$image" --format '{{.Id}}' | cut -c8-19) $revision"
done
[ "$status" -eq 0 ] && echo "PASS: all $(echo $services | wc -w) images for $tag are present" || echo "FAIL: do not switch containers" >&2
exit "$status"
