import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';

const _relationships = {'Parent': 'Veli', 'Mother': 'Anne', 'Father': 'Baba', 'LegalGuardian': 'Yasal vasi', 'Other': 'Yakını'};
const attendanceLabels = {'Present': 'Geldi', 'Late': 'Geç geldi', 'Absent': 'Gelmedi', 'Excused': 'İzinli'};
const _completion = {'Done': 'Yaptı', 'Partial': 'Eksik yaptı', 'NotDone': 'Yapmadı', 'NotMarked': 'İşaretlenmedi'};
const _methods = {'Cash': 'Nakit', 'BankTransfer': 'Havale / EFT'};

String relationshipText(String value) => _relationships[value] ?? 'Veli';
String attendanceText(String value) => attendanceLabels[value] ?? value;
String completionText(String value) => _completion[value] ?? value;
String paymentMethodText(String value) => _methods[value] ?? value;

/// "Geldi 10 · Geç geldi 1 · Gelmedi 2": only the kinds that happened, in a fixed order.
String attendanceSummary(Iterable<String> statuses) => [
      for (final kind in attendanceLabels.keys)
        if (statuses.where((s) => s == kind).length case final n when n > 0) '${attendanceLabels[kind]} $n',
    ].join(' · ');

/// "1.250,00 ₺"
String money(num value) {
  final negative = value < 0;
  final cents = (value.abs() * 100).round();
  final whole = (cents ~/ 100).toString().replaceAllMapped(RegExp(r'\B(?=(\d{3})+(?!\d))'), (_) => '.');
  return '${negative ? '-' : ''}$whole,${(cents % 100).toString().padLeft(2, '0')} ₺';
}

/// "19 Aralık Cuma, 14:00–15:00" in Turkey's time.
String lessonTime(DateTime startsAt, DateTime endsAt) {
  final s = istanbul(startsAt), e = istanbul(endsAt);
  return '${dayLabel(DateTime.utc(s.year, s.month, s.day))}, ${clock(s.hour * 60 + s.minute)}–${clock(e.hour * 60 + e.minute)}';
}

/// "18 Aralık" for a day without time (installment due dates).
String dueText(String day) => dayMonth(parseDay(day));

@immutable
class Child {
  Child(Json j)
      : id = '${j['studentId']}', name = '${j['studentName'] ?? ''}', workspaceId = '${j['workspaceId']}',
        workspaceName = '${j['workspaceName'] ?? ''}', relationship = '${j['relationship'] ?? ''}', isPayer = j['isPayer'] == true;
  final String id, name, workspaceId, workspaceName, relationship;
  final bool isPayer;
}

/// The children grouped by institution, both in Turkish alphabetical order.
List<({String workspaceName, List<Child> children})> childrenByInstitution(List<Child> children) {
  final groups = <String, List<Child>>{};
  for (final c in children) { (groups[c.workspaceId] ??= []).add(c); }
  int order(String a, String b) => turkishKey(a).compareTo(turkishKey(b));
  return [
    for (final g in groups.values) (workspaceName: g.first.workspaceName, children: [...g]..sort((a, b) => order(a.name, b.name))),
  ]..sort((a, b) => order(a.workspaceName, b.workspaceName));
}

/// A sort key that puts Ç after C, Ğ after G, İ after I and so on.
String turkishKey(String text) {
  const alphabet = 'aâbcçdefgğhıiîjklmnoöprsştuûüvyz';
  final buffer = StringBuffer();
  for (final ch in text.replaceAll('I', 'ı').replaceAll('İ', 'i').toLowerCase().split('')) {
    final i = alphabet.indexOf(ch);
    buffer.writeCharCode(i < 0 ? 0x100 + ch.codeUnitAt(0) : 0x41 + i);
  }
  return buffer.toString();
}

@immutable
class Lesson {
  Lesson(Json j)
      : courseName = '${j['courseName'] ?? ''}', subject = asText(j['subject']), groupName = asText(j['groupName']),
        teacherName = asText(j['teacherName']), startsAt = asTime(j['startsAt']) ?? DateTime.now().toUtc(),
        endsAt = asTime(j['endsAt']) ?? DateTime.now().toUtc(), cancelled = j['status'] == 'Cancelled';
  final String courseName;
  final String? subject, groupName, teacherName;
  final DateTime startsAt, endsAt;
  final bool cancelled;
}

@immutable
class Attendance {
  Attendance(Json j)
      : courseName = '${j['courseName'] ?? ''}', subject = asText(j['subject']), startsAt = asTime(j['startsAt']) ?? DateTime.now().toUtc(),
        endsAt = asTime(j['endsAt']) ?? DateTime.now().toUtc(), status = '${j['status'] ?? ''}';
  final String courseName, status;
  final String? subject;
  final DateTime startsAt, endsAt;
}

@immutable
class Homework {
  Homework(Json j)
      : id = '${j['assignmentId']}', courseName = '${j['courseName'] ?? ''}', title = '${j['title'] ?? ''}', instructions = asText(j['instructions']),
        dueAt = asTime(j['dueAt']), completion = '${j['completion'] ?? 'NotMarked'}', note = asText(j['completionNote']), score = asDouble(j['score']),
        feedback = asText(j['feedback']);
  final String id, courseName, title, completion;
  final String? instructions, note, feedback;
  final DateTime? dueAt;
  final double? score;
}

@immutable
class Finance {
  Finance(Json j)
      : balance = asDouble(j['balance']) ?? 0, totalCharges = asDouble(j['totalCharges']) ?? 0, totalPayments = asDouble(j['totalPayments']) ?? 0,
        installments = [for (final i in asMaps(j['installments'])) (label: '${i['label'] ?? ''}', amount: asDouble(i['amount']) ?? 0,
            remaining: asDouble(i['remainingAmount']) ?? 0, dueOn: '${i['dueOn'] ?? ''}')],
        payments = [for (final p in asMaps(j['payments'])) (method: '${p['method'] ?? ''}', amount: asDouble(p['amount']) ?? 0,
            receivedAt: asTime(p['receivedAt']))];
  final double balance, totalCharges, totalPayments;
  final List<({String label, double amount, double remaining, String dueOn})> installments;
  final List<({String method, double amount, DateTime? receivedAt})> payments;
}

class Announcement {
  Announcement(Json j)
      : id = '${j['id']}', workspaceName = '${j['workspaceName'] ?? ''}', title = '${j['title'] ?? ''}', body = '${j['body'] ?? ''}',
        sentAt = asTime(j['sentAt']), studentNames = [for (final n in (j['studentNames'] is List ? j['studentNames'] as List : const [])) '$n'],
        read = j['readAt'] != null;
  final String id, workspaceName, title, body;
  final DateTime? sentAt;
  final List<String> studentNames;
  bool read;
}

/// The guardian's own pages on maxkampüs (veli planı Aşama 4–6). Child data is not kept on the phone:
/// when the institution removes the link nothing of the child stays behind.
class GuardianApi {
  const GuardianApi(this.api);
  final Api api;
  static const base = '/api/course-management/v1/me/guardian';
  static String _id(String id) => Uri.encodeComponent(id);

  Future<List<Child>> children() async => [for (final c in asMaps(await api.get('$base/children'))) Child(c)];
  Future<List<Lesson>> lessons(String child) async => [for (final x in asMaps(await api.get('$base/children/${_id(child)}/lessons'))) Lesson(x)];
  Future<List<Attendance>> attendance(String child) async =>
      [for (final x in asMaps(await api.get('$base/children/${_id(child)}/attendance'))) Attendance(x)];
  Future<List<Homework>> homework(String child) async =>
      [for (final x in asMaps(await api.get('$base/children/${_id(child)}/assignments'))) Homework(x)];

  /// 404 unless the institution marked this account as the child's payer.
  Future<Finance> finance(String child) async => Finance(asMap(await api.get('$base/children/${_id(child)}/finance')) ?? const {});

  /// 404 while announcements are switched off on the server.
  Future<List<Announcement>> announcements() async => [for (final x in asMaps(await api.get('$base/announcements'))) Announcement(x)];
  Future<void> markAnnouncementRead(String id) => api.post('$base/announcements/${_id(id)}/read');
}

final guardianApiProvider = Provider<GuardianApi>((ref) => GuardianApi(ref.read(apiProvider)));
