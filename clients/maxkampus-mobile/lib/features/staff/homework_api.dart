import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../guardian/guardian_api.dart' show completionText;
import 'lesson_api.dart';

@immutable
class Homework {
  Homework(Json j)
      : id = '${j['id']}', title = '${j['title'] ?? ''}', instructions = asText(j['instructions']), courseName = asText(j['courseName']),
        groupId = asText(j['groupId']), oneToOne = asText(j['studentId']) != null, dueAt = asTime(j['dueAt'])!, studentCount = asInt(j['recipientCount']) ?? 0;
  final String id, title;
  final String? instructions, courseName, groupId;
  final bool oneToOne;
  final DateTime dueAt;
  final int studentCount;
  DateTime get dueDay => dayOf(dueAt);
}

@immutable
class HomeworkStudent {
  HomeworkStudent(Json j)
      : id = '${j['studentId']}', name = '${j['studentName'] ?? ''}', mark = homeworkMarks.contains(j['completion']) ? j['completion'] as String : null,
        note = asText(j['note']), score = asDouble(j['score']), feedback = asText(j['feedback']);
  final String id, name;

  /// One of [homeworkMarks]; null when not marked.
  final String? mark;
  final String? note, feedback;
  final double? score;

  /// "Puan 72,5 · Not: 3. soru boş · Geri bildirim var"
  String get summary => [if (score != null) 'Puan ${decimal(score!)}', if (note != null) 'Not: $note', if (feedback != null) 'Geri bildirim var'].join(' · ');
}

@immutable
class Group {
  Group(Json j) : id = '${j['id']}', name = '${j['name'] ?? ''}', courseId = '${j['courseId']}', courseName = '${j['courseName'] ?? ''}',
        archived = j['archivedAt'] != null, studentCount = asInt(j['studentCount']) ?? 0;
  final String id, name, courseId, courseName;
  final bool archived;
  final int studentCount;
}

/// In the order they are shown.
const homeworkMarks = ['Done', 'Partial', 'NotDone'];
const _markNumbers = {'Done': 1, 'Partial': 2, 'NotDone': 3};
const maxTitle = 160, maxInstructions = 4000, maxNote = 500, maxFeedback = 3000;

/// "Yaptı 12 · Eksik yaptı 2": only the marks that were given.
String homeworkSummary(Iterable<String> marks) => [
      for (final m in homeworkMarks) if (marks.where((x) => x == m).length case final n when n > 0) '${completionText(m)} $n',
    ].join(' · ');

/// Reads a score of 0–100 with at most two decimals, written with a comma or a dot. Null when it is not one.
double? parseScore(String text) {
  if (!RegExp(r'^\d{1,3}([.,]\d{1,2})?$').hasMatch(text.trim())) return null;
  final value = parseDecimal(text);
  return value != null && value <= 100 ? value : null;
}

/// The end of a homework's last day, the same hour the web panel uses (18:00 in Turkey).
DateTime dueMoment(DateTime day) => DateTime.utc(day.year, day.month, day.day, 15);

/// The first day that is not over yet.
DateTime firstDueDay([DateTime? now]) {
  final moment = now ?? DateTime.now().toUtc(), day = dayOf(moment);
  return moment.isBefore(dueMoment(day)) ? day : day.add(const Duration(days: 1));
}

const _problems = {
  'Assignment.NoActiveRecipients': 'Grupta etkin öğrenci yok.',
  'Assignment.InvalidInput': 'Ödev bilgilerini kontrol edin; başlık ve son gün gerekli.',
  'Assignment.ConcurrentCreation': 'Ödev aynı anda iki kez gönderildi. Listeye dönüp kontrol edin.',
  'Assignment.IdempotencyConflict': 'Bu ödev önceki denemede kaydedilmiş. Listeye dönüp kontrol edin.',
  'Group.Archived': 'Bu grup arşivlenmiş; yeni ödev verilemez.',
  'AssignmentCompletion.InvalidInput': 'Ödev durumu ya da not geçersiz.',
  'AssignmentReview.InvalidInput': 'Puanı ve geri bildirimi kontrol edin.',
};

final homeworkApiProvider = Provider<HomeworkApi>((ref) => HomeworkApi(ref.read(apiProvider)));

/// Nothing here is kept on the phone, as with lessons.
class HomeworkApi {
  HomeworkApi(this._api);
  final Api _api;
  static const _page = 200;
  static String _base(String workspaceId) => '${LessonApi.base(workspaceId)}/assignments';

  /// Every homework: the server lists the oldest first, so the newest are on the last page.
  Future<List<Homework>> all(String workspaceId) async {
    final found = <String, Homework>{};
    for (var skip = 0; ; skip += _page) {
      final rows = asMaps(await _api.get(_base(workspaceId), query: {'skip': skip, 'take': _page}));
      for (final j in rows) { final h = Homework(j); found[h.id] = h; }
      if (rows.length < _page) return found.values.toList();
    }
  }

  Future<List<Group>> groups(String workspaceId) async => [for (final j in asMaps(await _api.get('${LessonApi.base(workspaceId)}/groups'))) Group(j)];

  Future<List<HomeworkStudent>> students(String workspaceId, String id) async => _students(await _api.get('${_base(workspaceId)}/$id/completions'));

  /// A mark replaces the note too, so each item carries the note that should stay.
  Future<List<HomeworkStudent>> mark(String workspaceId, String id, Iterable<({String student, String mark, String? note})> items) async =>
      _students(await explained<dynamic>(_problems, () => _api.put('${_base(workspaceId)}/$id/completions',
          {'items': [for (final i in items) {'studentId': i.student, 'completion': _markNumbers[i.mark], 'note': i.note}]})));

  Future<void> grade(String workspaceId, String id, String student, {double? score, String? feedback}) => explained<dynamic>(_problems,
      () => _api.put('${_base(workspaceId)}/$id/submissions/$student/grade', {'score': score, 'feedback': feedback}));

  /// [id] stays the same when it is sent again, so a lost answer does not make a second homework.
  Future<void> create(String workspaceId, {required String id, required Group group, required String title, String? instructions, required DateTime day}) =>
      explained<dynamic>(_problems, () => _api.post(_base(workspaceId), {'id': id, 'courseId': group.courseId, 'groupId': group.id, 'studentId': null,
        'title': title, 'instructions': instructions, 'dueAt': dueMoment(day).toIso8601String()}));

  static List<HomeworkStudent> _students(dynamic raw) => [for (final j in asMaps(raw)) HomeworkStudent(j)];
}
