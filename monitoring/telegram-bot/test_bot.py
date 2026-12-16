"""Run: python -B -m unittest discover -s monitoring/telegram-bot"""
import os
import tempfile
import unittest
import urllib.error

import bot as module

GROUP, OWNER, STRANGER = -100, 7, 8


class FakeTelegram:
    def __init__(self):
        self.calls = []

    def call(self, method, **payload):
        self.calls.append((method, payload))
        return {}

    def send(self, chat, text, **extra):
        self.calls.append(("send", {"chat": chat, "text": text, **extra}))

    def texts(self):
        return [p["text"] for m, p in self.calls if m in ("send", "editMessageText")]


class FakePrometheus:
    def __init__(self):
        self.values, self.alerts, self.down = {}, [], False

    def query(self, expression):
        if self.down:
            raise module.Unavailable
        return next((rows for key, rows in self.values.items() if key in expression), [])

    def scalar(self, expression):
        rows = self.query(expression)
        return rows[0][1] if rows else None

    def firing(self):
        return self.alerts


class BotTests(unittest.TestCase):
    def setUp(self):
        self.now = 1_000_000.0
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.request = os.path.join(self.folder.name, "backup-request")
        self.telegram, self.prometheus = FakeTelegram(), FakePrometheus()
        self.bot = module.Bot(self.telegram, self.prometheus, GROUP, {OWNER}, self.request, clock=lambda: self.now)
        self.bot.username = "alarm_bot"

    def say(self, text, user=OWNER, chat=GROUP, age=0):
        self.bot.handle({"update_id": 1, "message": {"text": text, "date": self.now - age, "chat": {"id": chat}, "from": {"id": user}}})

    def press(self, data, user=OWNER, chat=GROUP):
        self.bot.handle({"update_id": 2, "callback_query": {"id": "q", "data": data, "from": {"id": user},
                                                           "message": {"message_id": 5, "chat": {"id": chat}}}})

    def test_strangers_and_other_chats_get_no_answer(self):
        self.say("/durum", user=STRANGER)
        self.say("/yedekal", user=STRANGER)
        self.say("/durum", chat=-999)
        self.say("/durum", user=STRANGER, chat=STRANGER)
        self.assertEqual(self.telegram.calls, [])

    def test_id_command_shows_only_the_senders_id_in_the_alert_group(self):
        self.say("/kimlik", user=STRANGER)
        self.assertIn("8", self.telegram.texts()[0])
        self.say("/kimlik", user=STRANGER, chat=-999)
        self.assertEqual(len(self.telegram.calls), 1)

    def test_old_plain_and_foreign_bot_messages_are_ignored(self):
        self.say("/durum", age=600)
        self.say("durum")
        self.say("/durum@other_bot")
        self.say("/rm -rf /")
        self.assertEqual(self.telegram.calls, [])
        self.say("/yardim@Alarm_Bot")
        self.assertEqual(len(self.telegram.calls), 1)

    def test_status_names_what_is_down_and_escapes_alert_text(self):
        self.prometheus.values = {
            'job="eduplatform-health"': [({"service": "payment-service"}, 0.0), ({"service": "ai-service"}, 1.0)],
            'job="eduplatform-sites"': [({"site": "maxkoc.com"}, 1.0)], "pg_up": [({}, 1.0)], "redis_up": [({}, 0.0)]}
        self.prometheus.alerts = [{"labels": {}, "annotations": {"summary": "a < b"}}]
        self.say("/durum")
        text = self.telegram.texts()[0]
        for part in ("🔴 Servisler: 1/2", "payment-service", "🟢 Siteler: 1/1", "🔴 Redis: ulaşılamıyor", "RabbitMQ: ölçüm yok", "Aktif alarm: 1", "a &lt; b"):
            self.assertIn(part, text)

    def test_missing_data_is_never_reported_as_healthy(self):
        for command in ("/durum", "/sunucu", "/ssl", "/yedek"):
            self.say(command)
        for text in self.telegram.texts():
            self.assertNotIn("🟢", text)
        self.prometheus.down = True
        self.say("/sunucu")
        self.assertIn("ulaşılamıyor", self.telegram.texts()[-1])

    def test_failed_backup_is_reported_with_the_last_good_one(self):
        self.prometheus.values = {"last_run": [({}, 1_765_930_000.0)], "last_success": [({}, 1_765_844_357.0)],
                                  "last_result": [({}, 0.0)], "last_size": [({}, 41_943_040.0)], "databases": [({}, 13.0)]}
        self.say("/yedek")
        self.assertIn("BAŞARISIZ", self.telegram.texts()[0])
        self.assertIn("13 veritabanı, 40 MB", self.telegram.texts()[0])

    def test_backup_needs_the_same_users_confirmation(self):
        self.say("/yedekal")
        self.assertFalse(os.path.exists(self.request))
        self.press("backup:yes:7", user=STRANGER)
        self.press("backup:yes:8", user=STRANGER)
        self.assertFalse(os.path.exists(self.request))
        self.press("backup:yes:7")
        self.assertTrue(os.path.exists(self.request))
        self.assertEqual(os.path.getsize(self.request), 0)

    def test_confirmation_expires_is_single_use_and_can_be_declined(self):
        self.press("backup:yes:7")
        self.say("/yedekal")
        self.now += module.CONFIRM_SECONDS + 1
        self.press("backup:yes:7")
        self.say("/yedekal")
        self.press("backup:no:7")
        self.press("backup:yes:7")
        self.assertFalse(os.path.exists(self.request))

    def test_second_backup_waits_and_the_result_is_announced_once(self):
        self.say("/yedekal")
        self.press("backup:yes:7")
        self.say("/yedekal")
        self.assertIn("zaten çalışıyor", self.telegram.texts()[-1])
        self.prometheus.values = {"last_run": [({}, self.now - 60)]}
        self.bot.check_pending()
        count = len(self.telegram.calls)
        self.prometheus.values = {"last_run": [({}, self.now + 20)], "last_result": [({}, 1.0)], "last_success": [({}, self.now + 20)]}
        self.bot.check_pending()
        self.bot.check_pending()
        self.assertEqual(len(self.telegram.calls), count + 1)
        self.assertIn("🟢 Son yedek başarılı", self.telegram.texts()[-1])
        self.say("/yedekal")
        self.assertIn("dakika sonra", self.telegram.texts()[-1])
        self.now += module.BACKUP_COOLDOWN
        self.say("/yedekal")
        self.assertIn("alınsın mı", self.telegram.texts()[-1])

    def test_backup_that_never_finishes_is_reported(self):
        self.say("/yedekal")
        self.press("backup:yes:7")
        self.now += module.BACKUP_TIMEOUT + 1
        self.prometheus.down = True
        self.bot.check_pending()
        self.assertIn("sonuçlanmadı", self.telegram.texts()[-1])

    def test_errors_never_reveal_the_token(self):
        error = urllib.error.HTTPError("https://api.telegram.org/botSECRET/x", 401, "no", {}, None)
        self.assertEqual(module.describe(error), "HTTP 401")
        self.assertNotIn("SECRET", module.describe(urllib.error.URLError("botSECRET")))


if __name__ == "__main__":
    unittest.main()
