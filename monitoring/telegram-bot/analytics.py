"""Site traffic from Google Analytics 4 for the Telegram bot (standard library only).

A Google Cloud service account with read-only ("Görüntüleyen") access to the GA4 properties signs its own token
(RS256, done here with plain integers), so the bot needs no extra package. Every property the account can see is
reported, so a new site only needs the account added to its property. Only visitors who accepted the cookie banner
are counted.
"""
import base64
import hashlib
import json
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import timedelta
from html import escape

SCOPE = "https://www.googleapis.com/auth/analytics.readonly"
TOKEN_URL = "https://oauth2.googleapis.com/token"
PROPERTIES_URL = "https://analyticsadmin.googleapis.com/v1beta/accountSummaries?pageSize=200"
REPORT_URL = "https://analyticsdata.googleapis.com/v1beta/{}:batchRunReports"
SHA256_DIGEST_INFO = bytes.fromhex("3031300d060960864801650304020105000420")
TOP = 3


class NotConfigured(Exception):
    """No service account key on the host."""


class AnalyticsUnavailable(Exception):
    """Google did not answer, or refused."""


# ---- RS256 without a crypto package -------------------------------------------------------
def _tlv(data, at):
    tag, length = data[at], data[at + 1]
    at += 2
    if length & 0x80:
        count = length & 0x7F
        length, at = int.from_bytes(data[at:at + count], "big"), at + count
    return tag, data[at:at + length], at + length


def _sequence(data):
    tag, body, _ = _tlv(data, 0)
    if tag != 0x30:
        raise ValueError("not a DER sequence")
    items, at = [], 0
    while at < len(body):
        tag, value, at = _tlv(body, at)
        items.append((tag, value))
    return items


def rsa_key(pem):
    """(n, d) from a PKCS#8 ("PRIVATE KEY") or PKCS#1 ("RSA PRIVATE KEY") PEM."""
    der = base64.b64decode("".join(line for line in pem.strip().splitlines() if not line.startswith("-----")))
    items = _sequence(der)
    if len(items) == 3 and items[1][0] == 0x30 and items[2][0] == 0x04:
        items = _sequence(items[2][1])
    numbers = [int.from_bytes(value, "big") for tag, value in items if tag == 0x02]
    if len(numbers) < 4:
        raise ValueError("not an RSA private key")
    return numbers[1], numbers[3]


def rs256(key, message):
    n, d = key
    size = (n.bit_length() + 7) // 8
    digest = SHA256_DIGEST_INFO + hashlib.sha256(message).digest()
    encoded = b"\x00\x01" + b"\xff" * (size - len(digest) - 3) + b"\x00" + digest
    return pow(int.from_bytes(encoded, "big"), d, n).to_bytes(size, "big")


def _b64(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def assertion(account, now):
    header = {"alg": "RS256", "typ": "JWT", "kid": account.get("private_key_id", "")}
    claims = {"iss": account["client_email"], "scope": SCOPE, "aud": TOKEN_URL, "iat": int(now), "exp": int(now) + 3600}
    unsigned = _b64(json.dumps(header).encode()) + "." + _b64(json.dumps(claims).encode())
    return unsigned + "." + _b64(rs256(rsa_key(account["private_key"]), unsigned.encode()))


# ---- Google APIs --------------------------------------------------------------------------
def http(url, body=None, headers=None, timeout=20):
    request = urllib.request.Request(url, data=body, headers=headers or {})
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return json.load(response)


class Analytics:
    def __init__(self, key_file, fetch=http, clock=time.time):
        self.key_file, self.fetch, self.clock = key_file, fetch, clock
        self._token, self._expires = None, 0

    def _account(self):
        try:
            with open(self.key_file, encoding="utf-8") as file:
                account = json.load(file)
        except FileNotFoundError as error:
            raise NotConfigured from error
        except (OSError, ValueError) as error:
            raise NotConfigured("unreadable key file") from error
        if not account.get("client_email") or not account.get("private_key"):
            raise NotConfigured("not a service account key")
        return account

    def _call(self, url, payload=None):
        if self._token is None or self.clock() > self._expires:
            account = self._account()
            form = urllib.parse.urlencode({"grant_type": "urn:ietf:params:oauth:grant-type:jwt-bearer",
                                           "assertion": assertion(account, self.clock())}).encode()
            try:
                answer = self.fetch(TOKEN_URL, form, {"Content-Type": "application/x-www-form-urlencoded"})
            except (OSError, ValueError) as error:
                raise AnalyticsUnavailable(describe(error)) from error
            self._token, self._expires = answer["access_token"], self.clock() + int(answer.get("expires_in", 3600)) - 300
        headers = {"Authorization": f"Bearer {self._token}", "Content-Type": "application/json"}
        try:
            return self.fetch(url, None if payload is None else json.dumps(payload).encode(), headers)
        except urllib.error.HTTPError as error:
            if error.code == 401:
                self._token = None
            raise AnalyticsUnavailable(describe(error)) from error
        except (OSError, ValueError) as error:
            raise AnalyticsUnavailable(describe(error)) from error

    def properties(self):
        answer = self._call(PROPERTIES_URL)
        return [(p["property"], p.get("displayName") or p["property"])
                for account in answer.get("accountSummaries", []) for p in account.get("propertySummaries", [])]

    def report(self, days, today):
        """Traffic of the `days` full days before `today`, with the same span before it to compare."""
        current = (today - timedelta(days=days), today - timedelta(days=1))
        previous = (today - timedelta(days=2 * days), today - timedelta(days=days + 1))
        span = [{"startDate": current[0].isoformat(), "endDate": current[1].isoformat(), "name": "now"}]
        both = span + [{"startDate": previous[0].isoformat(), "endDate": previous[1].isoformat(), "name": "before"}]
        top = lambda dimension, metric: {"dateRanges": span, "dimensions": [{"name": dimension}], "metrics": [{"name": metric}],
                                         "orderBys": [{"metric": {"metricName": metric}, "desc": True}], "limit": TOP}
        requests = [{"dateRanges": both, "metrics": [{"name": "activeUsers"}, {"name": "sessions"}, {"name": "screenPageViews"}]},
                    top("pagePath", "screenPageViews"), top("sessionSource", "sessions")]
        sites = []
        for name, title in self.properties():
            reports = self._call(REPORT_URL.format(name), {"requests": requests}).get("reports", [])
            reports += [{}] * (3 - len(reports))
            totals = {"now": [0, 0, 0], "before": [0, 0, 0]}
            for row in reports[0].get("rows", []):
                key = row.get("dimensionValues", [{"value": "now"}])[0]["value"]
                totals[key if key in totals else "now"] = [int(float(m["value"])) for m in row["metricValues"]]
            pairs = lambda report: [(row["dimensionValues"][0]["value"], int(float(row["metricValues"][0]["value"])))
                                    for row in report.get("rows", [])]
            sites.append({"title": title, "users": totals["now"][0], "sessions": totals["now"][1], "views": totals["now"][2],
                          "users_before": totals["before"][0], "pages": pairs(reports[1]), "sources": pairs(reports[2])})
        return current, sites


def describe(error):
    return f"HTTP {error.code}" if isinstance(error, urllib.error.HTTPError) else type(error).__name__


# ---- message ------------------------------------------------------------------------------
def number(value):
    return f"{value:,}".replace(",", ".")


def change(now, before):
    if before == 0:
        return " (yeni)" if now else ""
    ratio = (now - before) / before
    return " (=)" if round(ratio * 100) == 0 else f" ({'▲' if ratio > 0 else '▼'} %{abs(ratio) * 100:.0f})"


def render(title, current, sites):
    start, end = current
    days = (end - start).days + 1
    lines = [f"📈 <b>{escape(title)}: {start:%d.%m}–{end:%d.%m.%Y}</b>"]
    if not sites:
        return lines[0] + "\nHesabın görebildiği Google Analytics mülkü yok."
    users, before = sum(s["users"] for s in sites), sum(s["users_before"] for s in sites)
    lines.append(f"Toplam {number(users)} ziyaretçi{change(users, before)}, {number(sum(s['sessions'] for s in sites))} oturum, "
                 f"{number(sum(s['views'] for s in sites))} sayfa görüntüleme")
    lines.append(f"<i>Parantez içi: önceki {days} güne göre.</i>")
    quiet = []
    for site in sorted(sites, key=lambda s: (-s["users"], s["title"].lower())):
        if not site["users"] and not site["views"]:
            quiet.append(escape(site["title"]))
            continue
        lines.append("")
        lines.append(f"<b>{escape(site['title'])}</b>: {number(site['users'])} ziyaretçi{change(site['users'], site['users_before'])}, "
                     f"{number(site['sessions'])} oturum, {number(site['views'])} sayfa")
        if site["pages"]:
            lines.append("   Sayfalar: " + ", ".join(f"{escape(path)} ({number(count)})" for path, count in site["pages"]))
        if site["sources"]:
            lines.append("   Kaynak: " + ", ".join(f"{escape(source)} ({number(count)})" for source, count in site["sources"]))
    if quiet:
        lines += ["", "Ziyaret yok: " + ", ".join(quiet)]
    lines += ["", "<i>Yalnız çerez bandında \"Kabul et\" diyen ziyaretçiler sayılır.</i>"]
    return "\n".join(lines)
