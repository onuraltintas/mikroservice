#!/bin/sh
# Alertmanager does not expand environment variables, so the Telegram settings are
# written to a tmpfs at startup. Neither the token nor the chat id is kept in Git.
set -eu
umask 077
source_config=/etc/alertmanager/alertmanager.yml
runtime=/run/alertmanager
token="${TELEGRAM_ALERT_BOT_TOKEN:-}"
chat="${TELEGRAM_ALERT_CHAT_ID:-}"

if [ -n "$token" ] && [ -n "$chat" ]; then
  digits="${chat#-}"
  case "$digits" in
    ''|*[!0-9]*) echo "TELEGRAM_ALERT_CHAT_ID must be a number, for example -1001234567890." >&2; exit 1 ;;
  esac
  printf '%s' "$token" > "$runtime/telegram-bot-token"
  sed "s/chat_id: -1/chat_id: $chat/" "$source_config" > "$runtime/alertmanager.yml"
elif [ -z "$token" ] && [ -z "$chat" ]; then
  echo "WARNING: Telegram is not configured; alerts are visible in the Alertmanager UI only." >&2
  sed 's/receiver: telegram/receiver: ui-only/' "$source_config" > "$runtime/alertmanager.yml"
else
  echo "Set both TELEGRAM_ALERT_BOT_TOKEN and TELEGRAM_ALERT_CHAT_ID, or neither." >&2
  exit 1
fi

unset TELEGRAM_ALERT_BOT_TOKEN TELEGRAM_ALERT_CHAT_ID token
exec /bin/alertmanager --config.file="$runtime/alertmanager.yml" --storage.path=/alertmanager "$@"
