#!/usr/bin/env bash
set -Eeuo pipefail

# Certbot invokes deploy hooks for every renewed lineage. Reload LiteSpeed only
# when an Eduİvme certificate changed (eduivme.com, maxkoc.com since 18.11.2026, maxkampus.com since 19.11.2026,
# onalsitetakip.com since 28.11.2026);
# unrelated sites keep their own hooks.
case "${RENEWED_LINEAGE:-}" in
  /etc/letsencrypt/live/eduivme.com|/etc/letsencrypt/live/maxkoc.com|/etc/letsencrypt/live/maxkampus.com|/etc/letsencrypt/live/onalsitetakip.com) ;;
  *) exit 0 ;;
esac

# The configuration test exits 1 on warnings too (the server has three long-known WARN lines), which stopped this hook
# and left the reload to another hook (10.12.2026). Stop only on an error line; warnings are printed and the reload goes on.
if ! check_output=$(/usr/local/lsws/bin/lshttpd -t 2>&1); then
  printf '%s\n' "$check_output" >&2
  if printf '%s\n' "$check_output" | grep -Eqi '\[(error|crit|fatal)\]|syntax error'; then
    echo "LiteSpeed configuration test failed; not reloading." >&2
    exit 1
  fi
fi
/usr/local/lsws/bin/lswsctrl reload
