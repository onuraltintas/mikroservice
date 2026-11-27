import 'package:intl/intl.dart';

final _money = NumberFormat.currency(locale: 'tr_TR', symbol: '₺', decimalDigits: 2);
final _date = DateFormat('dd.MM.yyyy', 'tr_TR');
const _months = ['Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran', 'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık'];

/// Kuruş → "1.250,00 ₺"
String money(num? minor) => _money.format((minor ?? 0) / 100);

String date(String? iso) {
  if (iso == null || iso.isEmpty) return '—';
  final d = DateTime.tryParse(iso);
  return d == null ? iso : _date.format(d.toLocal());
}

String period(String? p) {
  if (p == null || p.length < 7) return p ?? '';
  return '${_months[int.parse(p.substring(5, 7)) - 1]} ${p.substring(0, 4)}';
}

String ago(String iso) {
  final d = DateTime.tryParse(iso);
  if (d == null) return '';
  final s = DateTime.now().difference(d.toLocal()).inSeconds;
  if (s < 60) return 'az önce';
  if (s < 3600) return '${s ~/ 60} dk önce';
  if (s < 86400) return '${s ~/ 3600} sa önce';
  if (s < 604800) return '${s ~/ 86400} gün önce';
  return date(iso);
}

/// Days from today to an ISO date (negative = past).
int daysUntil(String isoDate) {
  final d = DateTime.parse(isoDate.substring(0, 10));
  final now = DateTime.now();
  return d.difference(DateTime(now.year, now.month, now.day)).inDays;
}

/// "1.250,50" / "1250.5" → 125050
int? parseMoney(String text) {
  var s = text.replaceAll(RegExp(r'[₺\s]'), '');
  if (s.isEmpty) return null;
  if (s.contains(',')) s = s.replaceAll('.', '').replaceAll(',', '.');
  final v = double.tryParse(s);
  return v == null || v < 0 ? null : (v * 100).round();
}

String todayIso() => DateFormat('yyyy-MM-dd').format(DateTime.now());
