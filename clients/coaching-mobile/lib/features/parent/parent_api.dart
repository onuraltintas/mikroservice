import 'package:flutter/foundation.dart';

import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../assignments/assignment_api.dart';

String firstName(String fullName) => fullName.trim().isEmpty ? 'Çocuğun' : fullName.trim().split(RegExp(r'\s+')).first;

/// 1250.5 -> '1.250,50 TL'.
String lira(double v) {
  final parts = v.abs().toStringAsFixed(2).split('.');
  final whole = parts[0].replaceAllMapped(RegExp(r'\B(?=(\d{3})+(?!\d))'), (_) => '.');
  return '${v < 0 ? '-' : ''}$whole,${parts[1]} TL';
}

/// A link to one child, with what the child shares of Koçluk.
@immutable
class ChildLink {
  const ChildLink({required this.studentId, required this.name, required this.verified, required this.uses, required this.shares});
  final String studentId, name;
  final bool verified, uses, shares;

  bool get visible => verified && uses && shares;
  String get first => firstName(name);
  String get hiddenText => uses && !shares
      ? '$first ilerlemesini seninle paylaşmayı kapattı. Paylaşımı kendi hesabından yeniden açabilir.'
      : '$first şu an Koçluk kullanmıyor. Kullanmaya başladığında ilerlemesi burada görünür.';

  factory ChildLink.fromJson(Json j) {
    final coaching = asMaps(j['products']).where((p) => p['product'] == 'Coaching').firstOrNull;
    return ChildLink(studentId: '${j['studentUserId']}', name: asText(j['studentName']) ?? 'Çocuğun',
        verified: j['status'] == 'Verified', uses: coaching?['studentHasAccess'] == true, shares: coaching?['visibleToParent'] == true);
  }
}

@immutable
class ChildWeek {
  const ChildWeek({required this.planned, required this.completed, required this.overdue, this.session, this.exam, required this.attention});
  final int planned, completed;
  final List<(String, DateTime)> overdue;
  final String? session, exam;
  final List<String> attention;

  String get line => planned > 0 ? 'Bu hafta $completed/$planned görev' : 'Bu hafta planlı görev yok';

  factory ChildWeek.fromJson(dynamic raw) {
    final j = dataOf(raw);
    final s = asMap(j['nextSession']), e = asMap(j['examCountdown']);
    final at = asTime(s?['startsAt']);
    return ChildWeek(planned: asInt(j['planned']) ?? 0, completed: asInt(j['completed']) ?? 0,
        overdue: [for (final o in asMaps(j['overdue'])) ('${o['title']}', parseDay('${o['date']}'))],
        session: s == null || at == null ? null : [asText(s['title']) ?? 'Koçluk seansı', istanbulDateTime(at), asText(s['teacherName'])].whereType<String>().join(', '),
        exam: e == null ? null : '${e['name']}, ${e['estimated'] == true ? 'yaklaşık ' : ''}${asInt(e['daysLeft']) ?? 0} gün '
            '(${dayMonth(parseDay('${e['date']}'))}${e['estimated'] == true ? ', tahmini tarih' : ''})',
        attention: [for (final a in asMaps(j['attention'])) ?asText(a['text'])]);
  }
}

@immutable
class AdherenceWeek {
  const AdherenceWeek(this.start, this.planned, this.completed, this.minutes);
  final DateTime start;
  final int planned, completed, minutes;
  static List<AdherenceWeek> list(dynamic raw) => [for (final w in asMaps(raw is Map ? raw['data'] : raw))
    AdherenceWeek(parseDay('${w['weekStart']}'), asInt(w['planned']) ?? 0, asInt(w['completed']) ?? 0, asInt(w['minutes']) ?? 0)];
}

@immutable
class ChildTask {
  const ChildTask({required this.date, this.start, required this.minutes, required this.title, required this.detail, required this.done});
  final DateTime date;
  final int? start;
  final int minutes;
  final String title, detail;
  final bool done;
  String get time => start == null ? '$minutes dk' : '${clock(start!)}–${clock(start! + minutes)}, $minutes dk';
}

@immutable
class ChildPlanWeek {
  const ChildPlanWeek(this.start, this.today, this.active, this.tasks);
  final DateTime start, today;
  final bool active;
  final List<ChildTask> tasks;
  factory ChildPlanWeek.fromJson(dynamic raw) {
    final j = dataOf(raw);
    return ChildPlanWeek(parseDay('${j['weekStart']}'), parseDay('${j['today']}'), j['hasActivePlan'] == true, [
      for (final t in asMaps(j['tasks']))
        ChildTask(date: parseDay('${t['date']}'), start: asInt(t['startMinute']), minutes: asInt(t['minutes']) ?? 0, title: '${t['title']}', done: t['completed'] == true,
            detail: [asText(t['lesson']) ?? 'Çalışma', if (asInt(t['questions']) case final q? when q > 0) '$q soru', if (t['continuation'] == true) 'yarım kalanın devamı'].join(', ')),
    ]);
  }
}

@immutable
class ChildReview {
  const ChildReview(this.notes, this.decisions);
  final List<({String note, String by})> notes;
  final List<({String title, String due, bool done, bool late})> decisions;
  bool get isEmpty => notes.isEmpty && decisions.isEmpty;
  factory ChildReview.fromJson(dynamic raw) {
    final j = dataOf(raw);
    return ChildReview([
      for (final r in asMaps(j['reviews']))
        if (asText(r['note']) case final note?)
          (note: note, by: [asText(r['teacherName']), if (asTime(r['reviewedAt']) case final at?) dayMonth(istanbul(at))].whereType<String>().join(', ')),
    ], [
      for (final d in asMaps(j['decisions']))
        (title: '${d['title']}', due: dayMonth(parseDay('${d['dueOn']}')), done: d['status'] == 'Completed', late: d['status'] != 'Completed' && d['isOverdue'] == true),
    ]);
  }
}

@immutable
class ChildAccess {
  const ChildAccess(this.enforced, this.has, this.plan, this.until);
  final bool enforced, has;
  final String? plan;
  final DateTime? until;
  factory ChildAccess.fromJson(dynamic raw) {
    final j = dataOf(raw);
    return ChildAccess(j['enforcementEnabled'] == true, j['hasAccess'] == true, asText(j['planName']), asTime(j['accessUntil']));
  }
}

@immutable
class ChildFee {
  const ChildFee(this.title, this.total, this.balance, this.cancelled, this.open);
  final String title;
  final double total, balance;
  final bool cancelled;

  /// Instalments that are not fully paid.
  final List<({DateTime due, double balance, bool late})> open;
}

@immutable
class ChildFees {
  const ChildFees(this.balance, this.overdue, this.agreements, this.total);
  final double balance, overdue;
  final List<ChildFee> agreements;
  final int total;
  factory ChildFees.fromJson(dynamic raw) {
    final j = dataOf(raw);
    final rows = [
      for (final a in asMaps(j['agreements']))
        ChildFee('${a['title']}', asDouble(a['totalAmount']) ?? 0, asDouble(a['balance']) ?? 0, a['isCancelled'] == true, [
          for (final i in asMaps(a['installments']))
            if ((asDouble(i['balance']) ?? 0) > 0) (due: parseDay('${i['dueOn']}'), balance: asDouble(i['balance'])!, late: i['isOverdue'] == true),
        ]),
    ];
    return ChildFees(asDouble(j['balance']) ?? 0, asDouble(j['overdueAmount']) ?? 0, rows, asInt(j['totalCount']) ?? rows.length);
  }
}

@immutable
class Announcement {
  const Announcement(this.id, this.institution, this.title, this.body, this.sentAt, this.isNew);
  final String id, institution, title, body;
  final DateTime? sentAt;
  final bool isNew;
}

@immutable
class AnnouncementPage {
  const AnnouncementPage(this.items, this.total);
  final List<Announcement> items;
  final int total;
  factory AnnouncementPage.fromJson(dynamic raw) {
    final j = dataOf(raw);
    return AnnouncementPage([for (final a in asMaps(j['items']))
      Announcement('${a['id']}', '${a['institutionName'] ?? ''}', '${a['title'] ?? ''}', '${a['body'] ?? ''}', asTime(a['sentAt']), a['isNew'] == true)], asInt(j['totalCount']) ?? 0);
  }
}

/// What a parent may read. The server decides on every call; nothing about a child is kept on the phone, so a child who
/// stops sharing leaves no copy behind.
class ParentApi {
  const ParentApi(this.api);
  final Api api;
  static const linksPath = '/api/users/me/parent-links', announcementsPath = '/api/coaching/parents/me/announcements';
  static String childPath(String id) => '/api/coaching/parents/me/children/$id';

  Future<List<ChildLink>> links() async => [for (final l in asMaps(await api.get(linksPath))) ChildLink.fromJson(l)];
  Future<ChildWeek> week(String id) async => ChildWeek.fromJson(await api.get('${childPath(id)}/week'));
  Future<List<AdherenceWeek>> adherence(String id) async => AdherenceWeek.list(await api.get('${childPath(id)}/adherence', query: {'weeks': 8}));
  Future<ChildReview> review(String id) async => ChildReview.fromJson(await api.get('${childPath(id)}/weekly-review'));
  Future<ChildPlanWeek> plan(String id, [DateTime? monday]) async =>
      ChildPlanWeek.fromJson(await api.get('${childPath(id)}/plan', query: monday == null ? null : {'weekStart': dateOnly(monday)}));
  Future<AssignmentPage> assignments(String id, int page) async => AssignmentPage.fromJson(await api.get('/api/assignments/student/$id', query: {'pageNumber': page, 'pageSize': 10}));
  Future<ChildAccess> access(String id) async => ChildAccess.fromJson(await api.get('/api/coaching/subscriptions/children/$id/access'));
  Future<ChildFees> fees(String id) async => ChildFees.fromJson(await api.get('/api/coaching/finance/children/$id'));
  Future<dynamic> announcements(int page) => api.get(announcementsPath, query: {'pageNumber': page, 'pageSize': 20});
}

/// One part of a page: a part that fails says so and leaves the rest readable.
@immutable
class Part<T> {
  const Part(this.value, [this.error]);
  final T? value;
  final ApiError? error;

  /// A refusal is passed on: then nothing about the child may be shown.
  static Future<Part<T>> of<T>(Future<T> call) async {
    try {
      return Part(await call);
    } on ApiError catch (e) {
      if (e.status == 403) rethrow;
      return Part(null, e);
    } on FormatException {
      return const Part(null, ApiError('Bilgi okunamadı.', status: 500));
    }
  }
}
