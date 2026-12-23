#!/usr/bin/env bash
# Removes old production images from the server and keeps the ones a release or a rollback needs.
# Decision 13.11.2026: `docker image prune -af` removed rollback images (2ac94f8, 7cd4ff0), so it was turned off.
# Decision 23.12.2026: every image has its own tag in .env (IDENTITY_SERVICE_TAG ...), so this nightly job can tell
# which version each service should run. Per image of $PRODUCTION_IMAGE_REPOSITORY it keeps:
#   - every image a container uses, running or stopped (an old stopped migrator keeps only its own image);
#   - the version .env names (<IMAGE_NAME>_TAG, else RELEASE_TAG), even before a container uses it;
#   - the reference: the oldest of the running versions and the .env version (during a release the running one),
#     and every version built after it (pulled for a release that has not switched yet);
#   - the KEEP_PREVIOUS (default 2) newest versions built before the reference, for a rollback.
# Everything else of that repository is removed with `docker rmi` (never forced: an image in use is refused).
# Images of other repositories (postgres, redis, ...) are left alone. Removed tags can be pulled again from GHCR with
# infrastructure/scripts/pull-release-images.sh <commit> <service>.
# Usage: prune-release-images.sh [--dry-run]   (EDUIVME_DIR, KEEP_PREVIOUS may be set)
set -eu
dry=false
[ "${1:-}" = "--dry-run" ] && dry=true
dir=${EDUIVME_DIR:-/opt/eduivme}
keep=${KEEP_PREVIOUS:-2}
case "$keep" in ''|*[!0-9]*) echo "KEEP_PREVIOUS must be a number" >&2; exit 2 ;; esac
env_file="$dir/.env"
[ -r "$env_file" ] || { echo "No readable $env_file" >&2; exit 3; }
env_value() { sed -n "s/^$1=//p" "$env_file" | tr -d '"\r' | tail -n 1; }
repo=$(env_value PRODUCTION_IMAGE_REPOSITORY)
case "$repo" in ghcr.io/*) ;; *) echo "PRODUCTION_IMAGE_REPOSITORY in .env must point to ghcr.io" >&2; exit 3 ;; esac
release_tag=$(env_value RELEASE_TAG)

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
docker ps -a --format '{{.Image}}' | sort -u > "$work/used"
docker ps --format '{{.Image}}' | sort -u > "$work/running"
docker images --format '{{.Repository}}:{{.Tag}}' | grep "^$repo/[a-z0-9-]*:[^<]" | sort -u > "$work/images" || true
[ -s "$work/images" ] || { echo "No $repo images on this server"; exit 0; }

removed=0; kept=0; failed=0
for name in $(sed "s#^$repo/##; s#:.*##" "$work/images" | sort -u); do
  variable="$(printf '%s' "$name" | tr 'a-z-' 'A-Z_')_TAG"
  tag=$(env_value "$variable"); [ -n "$tag" ] || tag=$release_tag
  # Build date of every version of this image, newest first.
  grep "^$repo/$name:" "$work/images" | while read -r image; do
    printf '%s %s\n' "$(docker image inspect -f '{{.Created}}' "$image")" "$image"
  done | sort -r > "$work/versions"
  # Protected: used by any container or named by .env. Reference: the oldest running or .env version present.
  : > "$work/protected"; : > "$work/current"
  grep "^$repo/$name:" "$work/used" >> "$work/protected" || true
  grep "^$repo/$name:" "$work/running" >> "$work/current" || true
  if [ -n "$tag" ]; then echo "$repo/$name:$tag" >> "$work/protected"; echo "$repo/$name:$tag" >> "$work/current"; fi
  reference=$(awk 'NR == FNR { p[$0] = 1; next } ($2 in p) { print $1 }' "$work/current" "$work/versions" | sort | head -n 1)
  if [ -z "$reference" ]; then
    echo "SKIP $name: no running container uses it and .env names no version that is here"; continue
  fi
  previous=0
  while read -r created image; do
    if grep -qxF "$image" "$work/protected" || ! [ "$created" \< "$reference" ]; then
      kept=$((kept + 1)); continue
    fi
    if [ "$previous" -lt "$keep" ]; then
      previous=$((previous + 1)); kept=$((kept + 1)); continue
    fi
    if $dry; then echo "WOULD REMOVE $image"; removed=$((removed + 1))
    elif docker rmi "$image" > /dev/null; then echo "REMOVED $image"; removed=$((removed + 1))
    else echo "FAILED $image" >&2; failed=$((failed + 1)); fi
  done < "$work/versions"
done
# Untagged layers left behind by the removals.
$dry || docker image prune -f > /dev/null
echo "$($dry && echo 'DRY RUN: ')kept $kept, removed $removed, failed $failed"
[ "$failed" -eq 0 ]
