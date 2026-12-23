import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../staff/lesson_api.dart' show LessonApi, WaitingLesson, explained;

const maxNote = 300, maxDescription = 200, maxMonths = 24;
const paymentMethods = {1: 'Nakit', 2: 'Havale / EFT'};
const expenseCategories = [
  (1, 'Rent', 'Kira'), (2, 'Salary', 'Maaş ve öğretmen ödemesi'), (3, 'Utilities', 'Faturalar'), (4, 'Materials', 'Malzeme ve kitap'),
  (5, 'Marketing', 'Reklam'), (6, 'Tax', 'Vergi ve sigorta'), (7, 'Maintenance', 'Bakım ve onarım'), (8, 'Other', 'Diğer'),
];

/// Kuruş, so that sums and comparisons are exact.
int centsOf(dynamic v) => ((asDouble(v) ?? 0) * 100).round();

/// Reads an amount as people type it in Turkey: "1250", "1.250", "1.250,50", also "1250.50". Null when it could mean something else.
int? parseCents(String text) {
  final t = text.replaceAll(RegExp(r'[\s₺]'), '');
  final m = RegExp(r'^(\d{1,3}(?:\.\d{3})+|\d+)(?:,(\d{1,2}))?$').firstMatch(t) ?? RegExp(r'^(\d+)\.(\d{1,2})$').firstMatch(t);
  if (m == null) return null;
  final whole = int.tryParse(m[1]!.replaceAll('.', ''));
  if (whole == null) return null;
  final cents = whole * 100 + int.parse((m[2] ?? '').padRight(2, '0'));
  return cents > 0 && cents <= 999999999999 ? cents : null;
}

@immutable
class OpenInstallment {
  OpenInstallment(Json j)
      : id = '${j['id']}', studentId = '${j['studentId']}', studentName = '${j['studentName'] ?? ''}', courseName = asText(j['courseName']), label = '${j['label'] ?? 'Taksit'}',
        remaining = centsOf(j['remaining'] ?? j['remainingAmount']), dueOn = parseDay('${j['dueOn']}'), overdueDays = asInt(j['overdueDays']) ?? 0;
  final String id, studentId, studentName, label;
  final String? courseName;

  /// In kuruş.
  final int remaining, overdueDays;
  final DateTime dueOn;
}

typedef InstallmentList = ({List<OpenInstallment> items, int total, int outstanding});

@immutable
class ExpenseItem {
  ExpenseItem(Json j)
      : category = '${j['category']}', amount = centsOf(j['amount']), spentOn = parseDay('${j['spentOn']}'), description = asText(j['description']),
        monthly = j['isMonthly'] == true, teacher = asText(j['teacherName']);
  final String category;
  final String? description, teacher;
  final int amount;
  final DateTime spentOn;
  final bool monthly;
  String get label => expenseCategories.where((c) => c.$2 == category).firstOrNull?.$3 ?? category;
}

typedef ExpenseList = ({List<ExpenseItem> items, int total, int sum});

/// A lesson of the day as the overview lists it.
@immutable
class DayLesson {
  DayLesson(Json j)
      : id = '${j['id']}', courseName = '${j['courseName'] ?? ''}', groupName = asText(j['groupName']), teacherName = asText(j['teacherName']), roomName = asText(j['roomName']),
        startsAt = asTime(j['startsAt'])!, endsAt = asTime(j['endsAt'])!, status = '${j['status']}', attendanceTaken = j['attendanceTaken'] == true;
  final String id, courseName, status;
  final String? groupName, teacherName, roomName;
  final DateTime startsAt, endsAt;
  final bool attendanceTaken;

  bool waits(DateTime now) => status == 'Scheduled' && !now.isBefore(endsAt);
  String? note(DateTime now) => switch (status) {
        'Cancelled' => 'İptal edildi', 'Completed' => 'Tamamlandı', 'InProgress' => 'Ders sürüyor',
        _ when waits(now) => attendanceTaken ? 'Tamamlanmayı bekliyor' : 'Yoklama bekliyor', _ => null };
}

@immutable
class OwnerDay {
  OwnerDay(Json j)
      : lessons = [for (final l in asMaps(j['todayLessons'])) DayLesson(l)], waiting = [for (final l in asMaps(j['lessonsWaitingForAttendance'])) WaitingLesson(l)],
        overdueCount = asInt(asMap(j['finance'])?['overdueCount']) ?? 0, overdueStudents = asInt(asMap(j['finance'])?['overdueStudentCount']) ?? 0,
        overdue = centsOf(asMap(j['finance'])?['overdueAmount']), collected = centsOf(asMap(j['finance'])?['monthCollections']);
  final List<DayLesson> lessons;
  final List<WaitingLesson> waiting;
  final int overdueCount, overdueStudents, overdue, collected;
}

/// Which open installments a payment closes: the oldest first, as in the web panel.
Map<String, int> allocate(int amount, Iterable<OpenInstallment> installments) {
  var left = amount;
  final parts = <String, int>{};
  for (final i in [...installments]..sort((a, b) => a.dueOn.compareTo(b.dueOn))) {
    if (left <= 0) break;
    final part = left < i.remaining ? left : i.remaining;
    if (part > 0) parts[i.id] = part;
    left -= part;
  }
  return parts;
}

const _problems = {
  'Payment.InvalidInput': 'Ödeme bilgilerini kontrol edin.',
  'Payment.InvalidAllocation': 'Ödemenin kapatacağı taksitler değişti. Listeyi aşağı çekip yenileyin.',
  'Payment.InstallmentReversed': 'Seçilen taksit iptal edilmiş. Listeyi aşağı çekip yenileyin.',
  'Payment.AllocationExceedsBalance': 'Taksitin kalan borcu değişti. Listeyi aşağı çekip yenileyin.',
  'Payment.IdempotencyConflict': 'Bu ödeme daha önce kaydedilmiş görünüyor. Öğrencinin borcunu kontrol edin.',
  'Expense.InvalidInput': 'Gider bilgilerini kontrol edin.',
  'Expense.IdempotencyConflict': 'Bu gider daha önce kaydedilmiş görünüyor. Gider listesini kontrol edin.',
};

final financeApiProvider = Provider<FinanceApi>((ref) => FinanceApi(ref.read(apiProvider)));

/// The owner's money pages (mobil personel planı M6). Taking a payment back and correcting an expense stay on the web.
class FinanceApi {
  const FinanceApi(this._api);
  final Api _api;
  static const pageSize = 50;
  static String base(String workspaceId) => '${LessonApi.base(workspaceId)}/finance';

  Future<OwnerDay> day(String workspace) async => OwnerDay(asMap(await _api.get('${LessonApi.base(workspace)}/overview')) ?? const {});

  /// The first [pages] pages, so a refreshed list keeps its length.
  Future<(List<Json>, Json)> _pages(String path, Map<String, dynamic> query, int pages) async {
    final rows = <String, Json>{};
    var last = const <String, dynamic>{};
    for (var page = 0; page < pages; page++) {
      last = asMap(await _api.get(path, query: {...query, 'skip': page * pageSize, 'take': pageSize})) ?? const {};
      final items = asMaps(last['items']);
      for (final i in items) { rows['${i['id']}'] = i; }
      if (items.length < pageSize) break;
    }
    return (rows.values.toList(), last);
  }

  Future<InstallmentList> installments(String workspace, {required String status, String search = '', int pages = 1}) async {
    final (rows, j) = await _pages('${base(workspace)}/installments', {'status': status, if (search.isNotEmpty) 'q': search}, pages);
    return (items: [for (final r in rows) OpenInstallment(r)], total: asInt(j['total']) ?? 0, outstanding: centsOf(j['outstanding']));
  }

  Future<List<OpenInstallment>> openOf(String workspace, String student) async {
    final account = asMap(await _api.get('${base(workspace)}/students/$student/account')) ?? const {};
    return [for (final i in asMaps(account['installments'])) if (i['reversalOfInstallmentId'] == null) OpenInstallment(i)].where((i) => i.remaining > 0).toList()
      ..sort((a, b) => a.dueOn.compareTo(b.dueOn));
  }

  static Json paymentRequest({required String id, required String student, required int method, required int amount, required DateTime day, required String note, required Map<String, int> parts}) => {
        'id': id, 'studentId': student, 'method': method, 'amount': amount / 100,
        // Noon in Turkey, as the web panel sends it.
        'receivedAt': '${dateOnly(day)}T09:00:00Z', 'note': note.isEmpty ? null : note,
        'allocations': [for (final p in parts.entries) {'installmentId': p.key, 'amount': p.value / 100}]};

  Future<void> recordPayment(String workspace, Json request) => explained<dynamic>(_problems, () async {
        try {
          return await _api.post('${base(workspace)}/payments', request);
        } on ApiError catch (e) {
          if (e.status != 404) rethrow;
          throw ApiError('Öğrenci bulunamadı ya da pasif. Pasif öğrenciye ödeme yazmak için önce panelden etkinleştirin.', status: 404, code: e.code);
        }
      });

  Future<ExpenseList> expenses(String workspace, DateTime month, {int pages = 1}) async {
    final (rows, j) = await _pages('${base(workspace)}/expenses', {'from': dateOnly(month), 'to': dateOnly(DateTime.utc(month.year, month.month + 1, 0))}, pages);
    return (items: [for (final r in rows) ExpenseItem(r)], total: asInt(j['total']) ?? 0, sum: centsOf(j['sum']));
  }

  Future<void> recordExpense(String workspace, Json request) => explained<dynamic>(_problems, () => _api.post('${base(workspace)}/expenses', request));
}
