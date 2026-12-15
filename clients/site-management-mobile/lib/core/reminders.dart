import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:timezone/data/latest_all.dart' as tz_data;
import 'package:timezone/timezone.dart' as tz;

import 'api.dart';
import 'format.dart';

/// 15.12.2026: due-date reminders the phone schedules for itself, without Firebase. Each time the resident's open charges
/// are loaded, this site's reminders are replaced: 3 days before the due date, on the day, and 3 days after if still open.
/// A payment made elsewhere is seen the next time the app is opened; the text says to ignore it if already paid.
class DueReminders {
  static const _storage = FlutterSecureStorage();
  static const _offKey = 'dueRemindersOff';
  static const channel = 'odemeler';
  static const hour = 10;
  static final _plugin = FlutterLocalNotificationsPlugin();
  static bool _tzReady = false;
  static bool _asked = false;

  static String payloadPrefix(String propertyId) => '/odemeler?site=$propertyId';

  static Future<bool> enabled() async {
    try { return await _storage.read(key: _offKey) != '1'; } catch (_) { return true; }
  }

  static Future<void> setEnabled(bool on) async {
    try { await _storage.write(key: _offKey, value: on ? '0' : '1'); } catch (_) {}
    if (!on) await cancelAll();
  }

  /// One reminder to be shown: when, title, text.
  @visibleForTesting
  static List<({DateTime at, String title, String body})> plan(List<Json> openCharges, String siteName, DateTime now) {
    final byDay = <String, int>{};
    for (final c in openCharges) {
      final left = (c['remainingMinorUnits'] as num?)?.toInt() ?? 0;
      if (left <= 0) continue;
      final day = (c['dueDate'] as String).substring(0, 10);
      byDay[day] = (byDay[day] ?? 0) + left;
    }
    final out = <({DateTime at, String title, String body})>[];
    final days = byDay.keys.toList()..sort();
    for (final day in days) {
      final due = DateTime.parse(day);
      final amount = money(byDay[day]);
      for (final (offset, title, body) in [
        (-3, 'Aidat hatırlatması', '$siteName: $amount için son ödeme günü ${date(day)}. Ödediyseniz dikkate almayın.'),
        (0, 'Bugün son ödeme günü', '$siteName: $amount bugün ödenmeli. Ödediyseniz dikkate almayın.'),
        (3, 'Ödemeniz gecikti', '$siteName: $amount tutarındaki borcun son ödeme günü ${date(day)} idi. Ödediyseniz dikkate almayın.'),
      ]) {
        final at = DateTime(due.year, due.month, due.day + offset, hour);
        if (at.isAfter(now) && at.isBefore(now.add(const Duration(days: 62)))) out.add((at: at, title: title, body: body));
      }
    }
    out.sort((a, b) => a.at.compareTo(b.at));
    return out.take(24).toList();
  }

  static bool get _supported => !kIsWeb && Platform.isAndroid;

  static void _ensureTz() {
    if (_tzReady) return;
    tz_data.initializeTimeZones();
    // Site Takip is used in Turkey; reminders ring at 10:00 Turkey time.
    tz.setLocalLocation(tz.getLocation('Europe/Istanbul'));
    _tzReady = true;
  }

  /// Replaces this site's reminders from its open charges.
  static Future<void> sync({required String propertyId, required String siteName, required List<Json> openCharges}) async {
    if (!_supported) return;
    try {
      await _cancelWhere((p) => p.startsWith(payloadPrefix(propertyId)));
      if (!await enabled()) return;
      final items = plan(openCharges, siteName, DateTime.now());
      if (items.isEmpty) return;
      if (!_asked) {
        _asked = true;
        await _plugin.resolvePlatformSpecificImplementation<AndroidFlutterLocalNotificationsPlugin>()?.requestNotificationsPermission();
      }
      _ensureTz();
      for (final r in items) {
        await _plugin.zonedSchedule(
          id: _id('$propertyId|${r.at.toIso8601String()}'),
          title: r.title,
          body: r.body,
          scheduledDate: tz.TZDateTime(tz.local, r.at.year, r.at.month, r.at.day, r.at.hour),
          notificationDetails: NotificationDetails(android: AndroidNotificationDetails(channel, 'Ödemeler ve hatırlatmalar',
            importance: Importance.high, priority: Priority.high, styleInformation: BigTextStyleInformation(r.body))),
          androidScheduleMode: AndroidScheduleMode.inexactAllowWhileIdle,
          payload: payloadPrefix(propertyId),
        );
      }
    } catch (e) {
      debugPrint('Due reminders off: $e');
    }
  }

  /// On sign-out, or when turned off: no reminders for any site.
  static Future<void> cancelAll() async {
    if (!_supported) return;
    try { await _cancelWhere((p) => p.startsWith('/odemeler?site=')); } catch (_) {}
  }

  static Future<void> _cancelWhere(bool Function(String payload) match) async {
    for (final p in await _plugin.pendingNotificationRequests()) {
      if (p.payload != null && match(p.payload!)) await _plugin.cancel(id: p.id);
    }
  }

  /// A stable id (FNV-1a) between 1e9 and 2e9, away from the ids push messages use for their own notifications.
  static int _id(String key) {
    var h = 0x811c9dc5;
    for (final c in key.codeUnits) { h ^= c; h = (h * 0x01000193) & 0xffffffff; }
    return 1000000000 + h % 1000000000;
  }
}
