"""Telegram commands for the monitoring stack (standard library only).

Read-only answers come from Prometheus; site traffic comes from Google Analytics (analytics.py). The only action is asking the host for the existing
nightly backup: the bot drops a request file and a root-owned systemd path unit starts the
fixed backup service. The bot has no Docker socket, no shell access and no database access.
"""
import json
import os
import signal
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime, timedelta, timezone
from html import escape

import analytics

TURKIYE = timezone(timedelta(hours=3))
MAX_MESSAGE_AGE = 120
CONFIRM_SECONDS = 120
BACKUP_COOLDOWN = 1800
BACKUP_TIMEOUT = 3600
TEXT_LIMIT = 4000
WEEKLY_REPORT = (0, 9)  # Monday 09:00, Türkiye
WEEKLY_RETRY = 3600
TRAFFIC_MAX_DAYS = 90

COMMANDS = [
    ("durum", "Servisler, siteler ve aktif alarmlar"),
    ("sunucu", "Disk, RAM ve CPU"),
    ("ssl", "SSL sertifikalarının kalan süresi"),
    ("yedek", "Son veritabanı yedeği"),
    ("yedekal", "Yeni yedek başlat (onay ister)"),
    ("trafik", "Son 7 günün site trafiği (/trafik 30: son 30 gün)"),
    ("kimlik", "Telegram kimliğiniz"),
    ("yardim", "Komut listesi"),
]


class Unavailable(Exception):
    """Prometheus could not answer."""


def http_json(url, payload=None, timeout=15):
    data = None if payload is None else json.dumps(payload).encode()
    request = urllib.request.Request(url, data=data, headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return json.load(response)


class Prometheus:
    def __init__(self, url, fetch=http_json):
        self.url, self.fetch = url.rstrip("/"), fetch

    def _get(self, path):
        try:
            body = self.fetch(self.url + path, timeout=10)
        except (OSError, ValueError) as error:
            raise Unavailable from error
        if body.get("status") != "success":
            raise Unavailable
        return body["data"]

    def query(self, expression):
        data = self._get("/api/v1/query?" + urllib.parse.urlencode({"query": expression}))
        return [(row["metric"], float(row["value"][1])) for row in data["result"]]

    def scalar(self, expression):
        rows = self.query(expression)
        return rows[0][1] if rows else None

    def firing(self):
        return [a for a in self._get("/api/v1/alerts")["alerts"] if a["state"] == "firing"]


class Telegram:
    def __init__(self, token, base="https://api.telegram.org", fetch=http_json):
        self._root, self.fetch = f"{base}/bot{token}/", fetch

    def call(self, method, http_timeout=15, **payload):
        return self.fetch(self._root + method, payload, timeout=http_timeout)["result"]

    def send(self, chat, text, **extra):
        return self.call("sendMessage", chat_id=chat, text=text[:TEXT_LIMIT], parse_mode="HTML",
                         disable_web_page_preview=True, **extra)


def percent(value):
    return f"%{value * 100:.0f}"


def size(value):
    for unit in ("B", "KB", "MB"):
        if value < 1024:
            return f"{value:.0f} {unit}"
        value /= 1024
    return f"{value:.1f} GB"


def when(timestamp):
    return datetime.fromtimestamp(timestamp, TURKIYE).strftime("%d.%m.%Y %H:%M")


class Bot:
    def __init__(self, telegram, prometheus, group, users, request_file, clock=time.time, traffic=None, weekly_file=None):
        self.telegram, self.prometheus = telegram, prometheus
        self.group, self.users = group, users
        self.request_file, self.clock = request_file, clock
        self.traffic_source, self.weekly_file = traffic, weekly_file
        self.weekly_sent, self.weekly_retry = self._read_weekly(), 0
        self.confirmations = {}
        self.pending = None
        self.last_request = None
        self.username = ""

    # ---- answers -------------------------------------------------------------------------
    def status(self):
        lines = []
        for title, job, label in (("Servisler", "eduplatform-health", "service"), ("Siteler", "eduplatform-sites", "site")):
            # An optional service that was never healthy here is not deployed, so it is not reported as down.
            rows = self.prometheus.query(
                f'probe_success{{job="{job}"}} and (probe_success{{job="{job}", optional=""}} '
                f'or max_over_time(probe_success{{job="{job}"}}[7d]) == 1)')
            down = sorted(metric.get(label, "?") for metric, value in rows if value != 1)
            if not rows:
                lines.append(f"⚪ {title}: ölçüm yok")
            elif down:
                lines.append(f"🔴 {title}: {len(rows) - len(down)}/{len(rows)} ayakta")
                lines += [f"   • {escape(name)}" for name in down]
            else:
                lines.append(f"🟢 {title}: {len(rows)}/{len(rows)} ayakta")
        for title, expression in (("PostgreSQL", "pg_up"), ("Redis", "redis_up"), ("RabbitMQ", 'up{job="rabbitmq"}')):
            value = self.prometheus.scalar(expression)
            lines.append(f"{'⚪' if value is None else '🟢' if value == 1 else '🔴'} {title}"
                         + (": ölçüm yok" if value is None else "" if value == 1 else ": ulaşılamıyor"))
        alerts = self.prometheus.firing()
        lines.append("")
        lines.append(f"<b>Aktif alarm: {len(alerts)}</b>" if alerts else "Aktif alarm yok.")
        lines += [f"• {escape(a['annotations'].get('summary', a['labels'].get('alertname', '?')))}" for a in alerts[:15]]
        return "<b>Durum</b>\n" + "\n".join(lines)

    def server(self):
        disk = 'node_filesystem_{}_bytes{{job="node", mountpoint="/host-disk"}}'
        values = (
            ("Boş disk", self.prometheus.scalar(disk.format("avail") + " / " + disk.format("size"))),
            ("Kullanılabilir RAM", self.prometheus.scalar('node_memory_MemAvailable_bytes{job="node"} / node_memory_MemTotal_bytes{job="node"}')),
            ("CPU kullanımı (5 dk)", self.prometheus.scalar('1 - avg(rate(node_cpu_seconds_total{job="node", mode="idle"}[5m]))')),
        )
        return "<b>Sunucu</b>\n" + "\n".join(f"{name}: {'ölçüm yok' if value is None else percent(value)}" for name, value in values)

    def certificates(self):
        rows = self.prometheus.query('(probe_ssl_earliest_cert_expiry{job="eduplatform-sites"} - time()) / 86400')
        if not rows:
            return "<b>SSL</b>\nÖlçüm yok."
        rows = sorted((value, metric.get("site", "?")) for metric, value in rows)
        return "<b>SSL: kalan gün</b>\n" + "\n".join(f"{'🟠' if days < 14 else '🟢'} {escape(site)}: {int(days)}" for days, site in rows)

    def backup_values(self):
        names = {"run": "last_run_timestamp_seconds", "success": "last_success_timestamp_seconds",
                 "ok": "last_result", "size": "last_size_bytes", "databases": "databases"}
        return {key: self.prometheus.scalar(f"eduivme_backup_{name}") for key, name in names.items()}

    def backup(self):
        value = self.backup_values()
        if value["run"] is None:
            return "<b>Yedek</b>\nHenüz yedek ölçümü yok. İlk yedekten sonra görünür."
        lines = ["🟢 Son yedek başarılı" if value["ok"] == 1 else "🔴 Son yedek BAŞARISIZ", f"Son çalışma: {when(value['run'])}"]
        if value["success"]:
            lines.append(f"Son başarılı yedek: {when(value['success'])}")
            lines.append(f"{int(value['databases'] or 0)} veritabanı, {size(value['size'] or 0)}")
        return "<b>Yedek</b>\n" + "\n".join(lines)

    def traffic(self, days=7, title=None):
        if self.traffic_source is None:
            return "Google Analytics bağlantısı kurulmadı."
        today = datetime.fromtimestamp(self.clock(), TURKIYE).date()
        try:
            current, sites = self.traffic_source.report(days, today)
        except analytics.NotConfigured:
            return "Google Analytics bağlantısı kurulmadı: sunucuda hizmet hesabı anahtarı yok."
        except analytics.AnalyticsUnavailable as error:
            log(f"Google Analytics did not answer ({error})")
            return "🔴 Google Analytics'e ulaşılamadı. Biraz sonra tekrar deneyin."
        midnight = datetime.combine(today, datetime.min.time(), TURKIYE).timestamp()
        try:
            consent = analytics.consent_counts(self.prometheus.query, days, self.clock() - midnight)
        except Unavailable:
            log("Prometheus did not answer the consent counts")
            consent = None
        return analytics.render(title or f"Trafik, son {days} gün", current, sites, consent,
                                min(days, analytics.CONSENT_MAX_DAYS))

    @staticmethod
    def help():
        return "<b>Komutlar</b>\n" + "\n".join(f"/{name} - {text}" for name, text in COMMANDS)

    # ---- backup request ------------------------------------------------------------------
    def backup_blocked(self):
        if self.pending:
            return "Bir yedek zaten çalışıyor. Bitince haber vereceğim."
        wait = 0 if self.last_request is None else self.last_request + BACKUP_COOLDOWN - self.clock()
        return f"Az önce yedek istendi. {int(wait // 60) + 1} dakika sonra tekrar deneyin." if wait > 0 else None

    def ask_backup(self, chat, user):
        blocked = self.backup_blocked()
        if blocked:
            self.telegram.send(chat, blocked)
            return
        self.confirmations[user] = (chat, self.clock() + CONFIRM_SECONDS)
        self.telegram.send(chat, "Tüm veritabanlarının yedeği şimdi alınsın mı?", reply_markup={"inline_keyboard": [[
            {"text": "Evet, yedek al", "callback_data": f"backup:yes:{user}"},
            {"text": "Vazgeç", "callback_data": f"backup:no:{user}"}]]})

    def confirm_backup(self, chat, user, accepted):
        expected = self.confirmations.pop(user, None)
        if expected is None or expected[0] != chat or expected[1] < self.clock():
            return "Onay süresi doldu. /yedekal ile yeniden başlatın."
        if not accepted:
            return "Yedek alınmadı."
        blocked = self.backup_blocked()
        if blocked:
            return blocked
        try:
            with open(self.request_file, "w", encoding="ascii"):
                pass
        except OSError as error:
            log(f"backup request could not be written: {type(error).__name__}")
            return "🔴 Yedek başlatılamadı: istek dosyası yazılamadı."
        self.last_request = self.clock()
        self.pending = (chat, self.last_request)
        return "Yedek isteği gönderildi. Bitince haber vereceğim."

    def check_pending(self):
        if not self.pending:
            return
        chat, since = self.pending
        try:
            run = self.prometheus.scalar("eduivme_backup_last_run_timestamp_seconds")
            text = self.backup() if run is not None and run >= int(since) else None
        except Unavailable:
            text = None
        if text is None and self.clock() - since > BACKUP_TIMEOUT:
            text = "🔴 Yedek bir saattir sonuçlanmadı. Sunucuda yedek servisini kontrol edin."
        if text:
            self.telegram.send(chat, text)
            self.pending = None

    # ---- weekly traffic report -----------------------------------------------------------
    def _read_weekly(self):
        try:
            with open(self.weekly_file, encoding="ascii") as file:
                return file.read().strip()
        except (OSError, TypeError):
            return ""

    def check_weekly(self):
        """Once per ISO week, from Monday 09:00 on; a bot that was down on Monday sends it when it is back."""
        now = datetime.fromtimestamp(self.clock(), TURKIYE)
        week = now.strftime("%G-W%V")
        if not self.weekly_sent:
            # First start: the report begins next Monday instead of arriving mid-week.
            self._write_weekly(week)
        if (self.traffic_source is None or week == self.weekly_sent or (now.weekday(), now.hour) < WEEKLY_REPORT
                or self.clock() < self.weekly_retry):
            return
        text = self.traffic(7, "Haftalık trafik")
        if not text.startswith("📈"):
            self.weekly_retry = self.clock() + WEEKLY_RETRY
            return
        self.telegram.send(self.group, text)
        self._write_weekly(week)

    def _write_weekly(self, week):
        self.weekly_sent = week
        try:
            with open(self.weekly_file, "w", encoding="ascii") as file:
                file.write(week)
        except (OSError, TypeError) as error:
            log(f"weekly report state could not be written: {type(error).__name__}")

    # ---- updates -------------------------------------------------------------------------
    def allowed(self, chat, user):
        """Only listed users, and only in the alert group or in their own private chat."""
        return user in self.users and chat in (self.group, user)

    def handle(self, update):
        if "callback_query" in update:
            self.handle_button(update["callback_query"])
            return
        message = update.get("message") or {}
        text, sender = message.get("text") or "", message.get("from") or {}
        if not text.startswith("/") or sender.get("is_bot") or "id" not in sender:
            return
        if self.clock() - message.get("date", 0) > MAX_MESSAGE_AGE:
            return
        chat, user = message["chat"]["id"], sender["id"]
        command, _, mention = text.split()[0][1:].lower().partition("@")
        if mention and mention != self.username:
            return
        if command == "kimlik" and chat in (self.group, user):
            self.telegram.send(chat, f"Telegram kimliğiniz: <code>{user}</code>")
            return
        if not self.allowed(chat, user):
            log("command from a user or chat that is not allowed was ignored")
            return
        if command == "yedekal":
            self.ask_backup(chat, user)
            return
        if command == "trafik":
            words = text.split()[1:]
            days = int(words[0]) if words and words[0].isdigit() else 7
            if not 1 <= days <= TRAFFIC_MAX_DAYS:
                self.telegram.send(chat, f"Gün sayısı 1 ile {TRAFFIC_MAX_DAYS} arasında olmalı. Örnek: /trafik 30")
                return
            self.telegram.send(chat, self.traffic(days))
            return
        answer = {"durum": self.status, "sunucu": self.server, "ssl": self.certificates,
                  "yedek": self.backup, "yardim": self.help, "start": self.help}.get(command)
        if answer is None:
            return
        try:
            reply = answer()
        except Unavailable:
            reply = "🔴 İzleme sistemine (Prometheus) ulaşılamıyor."
        self.telegram.send(chat, reply)

    def handle_button(self, query):
        user, message = query["from"]["id"], query.get("message") or {}
        chat = (message.get("chat") or {}).get("id")
        parts = (query.get("data") or "").split(":")
        valid = len(parts) == 3 and parts[0] == "backup" and parts[1] in ("yes", "no") and parts[2] == str(user)
        if not valid or not self.allowed(chat, user):
            self.telegram.call("answerCallbackQuery", callback_query_id=query["id"], text="Bu düğme size ait değil.")
            return
        reply = self.confirm_backup(chat, user, parts[1] == "yes")
        self.telegram.call("answerCallbackQuery", callback_query_id=query["id"])
        self.telegram.call("editMessageText", chat_id=chat, message_id=message["message_id"], text=reply)

    def run(self):
        self.username = self.telegram.call("getMe")["username"].lower()
        self.telegram.call("setMyCommands", commands=[{"command": name, "description": text} for name, text in COMMANDS])
        log(f"listening for {len(self.users)} user(s)")
        offset, delay = 0, 1
        while True:
            try:
                wait = 5 if self.pending else 50
                updates = self.telegram.call("getUpdates", http_timeout=wait + 10, offset=offset, timeout=wait,
                                             allowed_updates=["message", "callback_query"])
                delay = 1
            except (OSError, ValueError, KeyError) as error:
                log(f"Telegram is unreachable ({describe(error)}); retrying in {delay} s")
                time.sleep(delay)
                delay = min(delay * 2, 60)
                continue
            for update in updates:
                offset = update["update_id"] + 1
                self.guard(self.handle, update)
            self.guard(self.check_pending)
            self.guard(self.check_weekly)

    @staticmethod
    def guard(action, *arguments):
        try:
            action(*arguments)
        except Exception as error:  # one bad update must not stop the bot
            log(f"{action.__name__} failed ({describe(error)})")


def describe(error):
    # Never log the URL: it contains the bot token.
    return f"HTTP {error.code}" if isinstance(error, urllib.error.HTTPError) else type(error).__name__


def log(text):
    print(text, flush=True)


def main():
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))
    token, group = os.environ.get("TELEGRAM_ALERT_BOT_TOKEN", ""), os.environ.get("TELEGRAM_ALERT_CHAT_ID", "")
    if not token or not group:
        log("Telegram is not configured; commands are off.")
        while True:
            time.sleep(3600)
    users = {int(part) for part in os.environ.get("TELEGRAM_COMMAND_USER_IDS", "").replace(",", " ").split()}
    if not users:
        log("TELEGRAM_COMMAND_USER_IDS is empty; only /kimlik is answered.")
    telegram = Telegram(token, os.environ.get("TELEGRAM_API_URL", "https://api.telegram.org"))
    prometheus = Prometheus(os.environ.get("PROMETHEUS_URL", "http://prometheus:9090"))
    traffic = analytics.Analytics(os.environ.get("GA_KEY_FILE", "/requests/ga-service-account.json"))
    bot = Bot(telegram, prometheus, int(group), users, os.environ.get("BACKUP_REQUEST_FILE", "/requests/backup-request"),
              traffic=traffic, weekly_file=os.environ.get("WEEKLY_REPORT_FILE", "/requests/traffic-weekly"))
    while True:
        try:
            bot.run()
        except (OSError, ValueError, KeyError) as error:
            log(f"start failed ({describe(error)}); retrying in 30 s")
            time.sleep(30)


if __name__ == "__main__":
    main()
