"""Run: python -B -m unittest discover -s monitoring/telegram-bot"""
import base64
import hashlib
import json
import os
import tempfile
import unittest
import urllib.error
import urllib.parse
from datetime import date, datetime

import analytics
import bot as module
from test_bot import GROUP, OWNER, STRANGER, FakePrometheus, FakeTelegram

# A throwaway key built from two Mersenne primes, so no private key sits in the repository.
P, Q, E = 2 ** 521 - 1, 2 ** 607 - 1, 65537
N, D = P * Q, pow(E, -1, (P - 1) * (Q - 1))


def der(tag, body):
    size = len(body)
    length = bytes([size]) if size < 128 else bytes([0x80 | ((size.bit_length() + 7) // 8)]) + size.to_bytes((size.bit_length() + 7) // 8, "big")
    return bytes([tag]) + length + body


def integer(value):
    raw = value.to_bytes(value.bit_length() // 8 + 1, "big")
    return der(0x02, raw)


def pem(label, data):
    text = base64.b64encode(data).decode()
    return f"-----BEGIN {label}-----\n" + "\n".join(text[i:i + 64] for i in range(0, len(text), 64)) + f"\n-----END {label}-----\n"


PKCS1 = der(0x30, b"".join(integer(v) for v in (0, N, E, D, P, Q, D % (P - 1), D % (Q - 1), pow(Q, -1, P))))
PKCS8 = der(0x30, integer(0) + der(0x30, der(0x06, bytes.fromhex("2a864886f70d010101")) + der(0x05, b"")) + der(0x04, PKCS1))
ACCOUNT = {"type": "service_account", "client_email": "rapor@proje.iam.gserviceaccount.com", "private_key_id": "k1",
           "private_key": pem("PRIVATE KEY", PKCS8)}


def report(rows):
    return {"rows": [{"dimensionValues": [{"value": d}], "metricValues": [{"value": str(v)} for v in values]} for d, values in rows]}


class FakeGoogle:
    def __init__(self):
        self.calls, self.fail, self.reports = [], None, {}

    def __call__(self, url, body=None, headers=None, timeout=20):
        self.calls.append((url, body, headers or {}))
        if self.fail:
            raise self.fail
        if url == analytics.TOKEN_URL:
            return {"access_token": "token-1", "expires_in": 3600}
        if url == analytics.PROPERTIES_URL:
            return {"accountSummaries": [{"propertySummaries": [{"property": name, "displayName": title}
                                                                for name, title in self.reports]}]}
        name = url.split("/v1beta/")[1].split(":")[0]
        return {"reports": next(value for (key, _), value in self.reports.items() if key == name)}


class SigningTests(unittest.TestCase):
    def test_both_key_formats_give_the_same_numbers(self):
        self.assertEqual(analytics.rsa_key(ACCOUNT["private_key"]), (N, D))
        self.assertEqual(analytics.rsa_key(pem("RSA PRIVATE KEY", PKCS1)), (N, D))

    def test_signature_verifies_with_the_public_key(self):
        signature = analytics.rs256((N, D), b"mesaj")
        size = (N.bit_length() + 7) // 8
        encoded = pow(int.from_bytes(signature, "big"), E, N).to_bytes(size, "big")
        digest = analytics.SHA256_DIGEST_INFO + hashlib.sha256(b"mesaj").digest()
        self.assertEqual(encoded, b"\x00\x01" + b"\xff" * (size - len(digest) - 3) + b"\x00" + digest)

    def test_assertion_carries_the_read_only_scope(self):
        header, claims, _ = analytics.assertion(ACCOUNT, 1000).split(".")
        decode = lambda part: json.loads(base64.urlsafe_b64decode(part + "=" * (-len(part) % 4)))
        self.assertEqual(decode(header), {"alg": "RS256", "typ": "JWT", "kid": "k1"})
        self.assertEqual(decode(claims), {"iss": ACCOUNT["client_email"], "scope": analytics.SCOPE, "aud": analytics.TOKEN_URL,
                                          "iat": 1000, "exp": 4600})


class AnalyticsTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.key = os.path.join(folder.name, "key.json")
        with open(self.key, "w", encoding="utf-8") as file:
            json.dump(ACCOUNT, file)
        self.now = 1_000_000.0
        self.google = FakeGoogle()
        self.google.reports = {
            ("properties/1", "eduivme"): [report([("now", (120, 150, 400)), ("before", (100, 130, 300))]),
                                          report([("/", (200,)), ("/blog/a<b", (50,))]), report([("google", (90,)), ("(direct)", (40,))]),
                                          report([("Istanbul", (70,)), ("(not set)", (9,))]), report([("Turkey", (110,)), ("Germany", (6,))])],
            ("properties/2", "maxkoç"): [{}, {}, {}, {}, {}],
            ("properties/3", "Onal Site Takip"): [{}],
        }
        self.analytics = analytics.Analytics(self.key, fetch=self.google, clock=lambda: self.now)

    def test_report_covers_every_property_and_both_spans(self):
        current, sites = self.analytics.report(7, date(2026, 12, 21))
        self.assertEqual(current, (date(2026, 12, 14), date(2026, 12, 20)))
        self.assertEqual(sites[0], {"title": "eduivme", "users": 120, "sessions": 150, "views": 400, "users_before": 100,
                                    "pages": [("/", 200), ("/blog/a<b", 50)], "sources": [("google", 90), ("(direct)", 40)],
                                    "cities": [("Istanbul", 70), ("(not set)", 9)], "countries": [("Turkey", 110), ("Germany", 6)]})
        self.assertEqual([r["dimensions"][0]["name"] for r in json.loads(self.google.calls[2][1])["requests"][1:]],
                         ["pagePath", "sessionSource", "city", "country"])
        self.assertEqual(sites[1]["users"], 0)
        body = json.loads(self.google.calls[2][1])["requests"]
        self.assertEqual([r["startDate"] for r in body[0]["dateRanges"]], ["2026-12-14", "2026-12-07"])
        self.assertEqual(body[0]["dateRanges"][1]["endDate"], "2026-12-13")
        token = urllib.parse.parse_qs(self.google.calls[0][1].decode())
        self.assertEqual(token["grant_type"], ["urn:ietf:params:oauth:grant-type:jwt-bearer"])
        self.assertEqual(self.google.calls[1][2]["Authorization"], "Bearer token-1")

    def test_token_is_reused_until_it_expires(self):
        self.analytics.report(7, date(2026, 12, 21))
        self.analytics.report(7, date(2026, 12, 21))
        self.assertEqual(sum(url == analytics.TOKEN_URL for url, _, _ in self.google.calls), 1)
        self.now += 3400
        self.analytics.report(7, date(2026, 12, 21))
        self.assertEqual(sum(url == analytics.TOKEN_URL for url, _, _ in self.google.calls), 2)

    def test_missing_key_and_google_errors(self):
        os.remove(self.key)
        with self.assertRaises(analytics.NotConfigured):
            self.analytics.report(7, date(2026, 12, 21))
        with open(self.key, "w", encoding="utf-8") as file:
            json.dump(ACCOUNT, file)
        self.google.fail = urllib.error.HTTPError(analytics.TOKEN_URL, 403, "x", {}, None)
        with self.assertRaises(analytics.AnalyticsUnavailable):
            self.analytics.report(7, date(2026, 12, 21))

    def test_message_ranks_sites_and_escapes_paths(self):
        text = analytics.render("Haftalık trafik", *self.analytics.report(7, date(2026, 12, 21)))
        self.assertIn("📈 <b>Haftalık trafik: 14.12–20.12.2026</b>", text)
        self.assertIn("Toplam 120 ziyaretçi (▲ %20), 150 oturum, 400 sayfa görüntüleme", text)
        self.assertIn("<b>eduivme</b>: 120 ziyaretçi (▲ %20), 150 oturum, 400 sayfa", text)
        self.assertIn("Sayfalar: / (200), /blog/a&lt;b (50)", text)
        self.assertIn("Kaynak: google (90), doğrudan (40)", text)
        self.assertIn("Şehir: Istanbul (70), bilinmiyor (9)", text)
        self.assertIn("Ülke: Türkiye (110), Almanya (6)", text)
        self.assertIn("Ziyaret yok: maxkoç, Onal Site Takip", text)
        self.assertIn("Onay sayıları şu an okunamadı.", text)
        self.assertIn("Kabul et", text)
        self.assertEqual(analytics.change(5, 0), " (yeni)")
        self.assertEqual(analytics.change(80, 100), " (▼ %20)")
        self.assertEqual(analytics.number(12345), "12.345")


class ConsentTests(unittest.TestCase):
    ROWS = {
        "consent_choices_total": [({"site": "eduivme", "choice": "kabul", "device": "telefon"}, 59.6),
                                  ({"site": "eduivme", "choice": "ret", "device": "telefon"}, 30.2),
                                  ({"site": "eduivme", "choice": "ret", "device": "bilgisayar"}, 9.9),
                                  ({"site": "onalsitetakip", "choice": "ret", "device": "telefon"}, 2.0),
                                  ({"site": "eduivme", "choice": "baska", "device": "telefon"}, 4.0)],
        "consent_sources_total": [({"site": "eduivme", "choice": "ret", "source": "instagram"}, 25.0),
                                  ({"site": "eduivme", "choice": "ret", "source": "dogrudan"}, 15.0),
                                  ({"site": "onalsitetakip", "choice": "ret", "source": "google"}, 2.0)],
    }

    def query(self, expression):
        self.expressions.append(expression)
        return next(rows for key, rows in self.ROWS.items() if key in expression)

    def setUp(self):
        self.expressions = []
        self.counts = analytics.consent_counts(self.query, 30, 3600.7)

    def test_counts_are_rounded_per_site_and_the_window_is_capped(self):
        self.assertEqual(self.counts["eduivme"]["kabul"], 60)
        self.assertEqual(self.counts["eduivme"]["ret"], 40)
        self.assertEqual(self.counts["eduivme"]["devices"]["ret"], {"telefon": 30, "bilgisayar": 10})
        self.assertEqual(self.counts["eduivme"]["sources"]["ret"], {"instagram": 25, "dogrudan": 15})
        self.assertIn("[14d] offset 3600s", self.expressions[0])
        self.assertEqual(analytics.site_key("maxkoç"), "maxkoc")
        self.assertEqual(analytics.site_key("Master Hizli Okuma"), "masterhizliokuma")
        self.assertEqual(analytics.site_key("maxöğren"), "maxogren")

    def test_message_adds_the_rate_the_estimate_and_who_refused(self):
        sites = [{"title": "eduivme", "users": 120, "sessions": 150, "views": 400, "users_before": 0, "pages": [], "sources": []},
                 {"title": "Onal Site Takip", "users": 0, "sessions": 0, "views": 0, "users_before": 0, "pages": [], "sources": []}]
        text = analytics.render("Trafik", (date(2026, 12, 1), date(2026, 12, 30)), sites, self.counts, 14)
        self.assertIn("Onay oranı: %59 kabul (60 kabul, 42 ret) · tahmini ~204 ziyaretçi", text)
        self.assertIn("   Onay: %60 kabul (60 kabul, 40 ret) · tahmini ~200 ziyaretçi", text)
        self.assertIn("   Reddedenler: telefon 30, bilgisayar 10 · kaynak: instagram 25, doğrudan 15", text)
        self.assertIn("<b>Onal Site Takip</b>: 0 ziyaretçi", text)
        self.assertIn("   Onay: %0 kabul (0 kabul, 2 ret)", text)
        self.assertNotIn("Ziyaret yok", text)
        self.assertIn("Onay sayıları son 14 güne göre.", text)
        self.assertIsNone(analytics.estimate(10, 4, 1))


class FakeTraffic:
    def __init__(self):
        self.calls, self.error = [], None

    def report(self, days, today):
        self.calls.append((days, today))
        if self.error:
            raise self.error
        return (today, today), [{"title": "eduivme", "users": 3, "sessions": 4, "views": 9, "users_before": 1, "pages": [], "sources": []}]


def at(text):
    return datetime.strptime(text, "%Y-%m-%d %H:%M").replace(tzinfo=module.TURKIYE).timestamp()


class TrafficCommandTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.state = os.path.join(folder.name, "traffic-weekly")
        self.now = at("2026-12-18 12:00")
        self.telegram, self.source = FakeTelegram(), FakeTraffic()
        self.bot = self.make()

    def make(self):
        bot = module.Bot(self.telegram, FakePrometheus(), GROUP, {OWNER}, os.path.join(os.path.dirname(self.state), "req"),
                         clock=lambda: self.now, traffic=self.source, weekly_file=self.state)
        bot.username = "alarm_bot"
        return bot

    def say(self, text, user=OWNER, chat=GROUP):
        self.bot.handle({"update_id": 1, "message": {"text": text, "date": self.now, "chat": {"id": chat}, "from": {"id": user}}})

    def test_command_takes_an_optional_day_count(self):
        self.say("/trafik")
        self.say("/trafik 30")
        self.say("/trafik 365")
        self.assertEqual(self.source.calls, [(7, date(2026, 12, 18)), (30, date(2026, 12, 18))])
        texts = self.telegram.texts()
        self.assertIn("Trafik, son 7 gün", texts[0])
        self.assertIn("Trafik, son 30 gün", texts[1])
        self.assertIn("1 ile 90 arasında", texts[2])

    def test_command_is_for_listed_users_only(self):
        self.say("/trafik", user=STRANGER)
        self.assertEqual(self.source.calls, [])

    def test_errors_become_plain_messages(self):
        self.source.error = analytics.NotConfigured()
        self.say("/trafik")
        self.source.error = analytics.AnalyticsUnavailable("HTTP 403")
        self.say("/trafik")
        self.assertIn("anahtarı yok", self.telegram.texts()[0])
        self.assertIn("ulaşılamadı", self.telegram.texts()[1])

    def test_consent_counts_come_from_prometheus_and_an_outage_only_adds_a_note(self):
        self.say("/trafik")
        self.bot.prometheus.down = True
        self.say("/trafik")
        self.assertNotIn("okunamadı", self.telegram.texts()[0])
        self.assertIn("Onay sayıları şu an okunamadı.", self.telegram.texts()[1])
        self.assertIn("3 ziyaretçi", self.telegram.texts()[1])

    def test_weekly_report_goes_to_the_group_once_from_monday_nine(self):
        self.bot.check_weekly()  # first start on a Friday: nothing this week
        self.assertEqual(self.telegram.texts(), [])
        self.now = at("2026-12-21 08:59")
        self.bot.check_weekly()
        self.assertEqual(self.telegram.texts(), [])
        self.now = at("2026-12-21 09:00")
        self.bot.check_weekly()
        self.now = at("2026-12-21 15:00")
        self.bot.check_weekly()
        self.assertEqual(len(self.telegram.texts()), 1)
        self.assertEqual(self.telegram.calls[0][1]["chat"], GROUP)
        self.assertIn("Haftalık trafik", self.telegram.texts()[0])
        self.assertEqual(self.source.calls, [(7, date(2026, 12, 21))])
        # A restart in the same week does not send it again.
        self.bot = self.make()
        self.bot.check_weekly()
        self.assertEqual(len(self.telegram.texts()), 1)

    def test_bot_down_on_monday_sends_it_later_and_a_failure_retries_in_an_hour(self):
        self.bot.check_weekly()
        self.source.error = analytics.AnalyticsUnavailable("HTTP 503")
        self.now = at("2026-12-22 10:00")
        self.bot.check_weekly()
        self.now += 1800
        self.bot.check_weekly()
        self.assertEqual(len(self.source.calls), 1)
        self.source.error = None
        self.now += 1800
        self.bot.check_weekly()
        self.assertEqual(len(self.telegram.texts()), 1)


if __name__ == "__main__":
    unittest.main()
