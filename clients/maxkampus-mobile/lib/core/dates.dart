// Turkish date and time formatting with fixed names (no locale initialization needed).

const _months = ['Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran', 'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık'];
const _days = ['Pazartesi', 'Salı', 'Çarşamba', 'Perşembe', 'Cuma', 'Cumartesi', 'Pazar'];
const _shortDays = ['Pzt', 'Sal', 'Çar', 'Per', 'Cum', 'Cmt', 'Paz'];

/// Converts a UTC timestamp to Turkey time (fixed UTC+3).
DateTime istanbul(DateTime utc) {
  final t = utc.toUtc().add(const Duration(hours: 3));
  return DateTime.utc(t.year, t.month, t.day, t.hour, t.minute, t.second, t.millisecond);
}

DateTime istanbulNow() => istanbul(DateTime.now().toUtc());

/// Today's calendar date in Istanbul.
DateTime today() {
  final now = istanbulNow();
  return DateTime.utc(now.year, now.month, now.day);
}

String dateOnly(DateTime d) =>
    '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

DateTime parseDay(String value) {
  final parts = value.split('T').first.split('-');
  return DateTime.utc(int.parse(parts[0]), int.parse(parts[1]), int.parse(parts[2]));
}

String clock(int minute) {
  final m = minute.clamp(0, 24 * 60 - 1);
  return '${(m ~/ 60).toString().padLeft(2, '0')}:${(m % 60).toString().padLeft(2, '0')}';
}

String dayMonth(DateTime d) => '${d.day} ${_months[d.month - 1]}';

String monthYear(DateTime d) => '${_months[d.month - 1]} ${d.year}';

String shortWeekday(int weekday) => _shortDays[(weekday - 1).clamp(0, 6)];

DateTime weekStartOf(DateTime d) {
  final day = DateTime.utc(d.year, d.month, d.day);
  return day.subtract(Duration(days: day.weekday - 1));
}

String weekRangeLabel(DateTime monday) {
  final sunday = monday.add(const Duration(days: 6));
  if (monday.month == sunday.month) return '${monday.day}–${sunday.day} ${_months[monday.month - 1]}';
  return '${dayMonth(monday)}–${dayMonth(sunday)}';
}

/// Formats a day relative to [reference] (Bugün / Yarın / Dün) or as '18 Aralık Cuma'.
String dayLabel(DateTime d, [DateTime? reference]) {
  final ref = reference ?? today();
  final a = DateTime.utc(d.year, d.month, d.day);
  final b = DateTime.utc(ref.year, ref.month, ref.day);
  return switch (a.difference(b).inDays) {
    0 => 'Bugün',
    1 => 'Yarın',
    -1 => 'Dün',
    _ => '${a.day} ${_months[a.month - 1]} ${_days[a.weekday - 1]}',
  };
}

/// Turkish locative suffix for a clock reading (e.g. 14:30 -> "'da", 14:15 -> "'te").
String clockLocative(int hour, int minute) {
  final n = minute == 0 ? hour : minute;
  final u = n % 10;
  if (u == 0) {
    return switch (n) {
      40 => "'ta",
      20 || 50 => "'de",
      _ => "'da",
    };
  }
  return switch (u) {
    3 || 4 || 5 => "'te",
    6 || 9 => "'da",
    _ => "'de",
  };
}

/// Formats a UTC timestamp in Istanbul time as '18 Aralık 14:30'.
String istanbulDateTime(DateTime utc) {
  final t = istanbul(utc);
  return '${dayMonth(t)} ${clock(t.hour * 60 + t.minute)}';
}
