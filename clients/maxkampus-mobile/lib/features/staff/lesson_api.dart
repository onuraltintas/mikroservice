import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';

/// What the teacher should do with a lesson now.
enum LessonStep { upcoming, running, needsAttendance, needsCompletion, completed, cancelled }

@immutable
class LessonStudent {
  LessonStudent(Json j) : id = '${j['studentId']}', name = '${j['displayName'] ?? ''}', attendance = asText(j['attendanceStatus']);
  final String id, name;

  /// A key of attendanceLabels; null when not marked.
  final String? attendance;
}

@immutable
class Lesson {
  Lesson(Json j)
      : id = '${j['id']}', courseName = '${j['courseName'] ?? ''}', groupName = asText(j['groupName']), roomName = asText(j['roomName']),
        startsAt = asTime(j['startsAt'])!, endsAt = asTime(j['endsAt'])!, status = '${j['status']}',
        // A student who left the lesson is not marked.
        students = [for (final s in asMaps(j['students'])) if (s['isActive'] != false) LessonStudent(s)];
  final String id, courseName, status;
  final String? groupName, roomName;
  final DateTime startsAt, endsAt;
  final List<LessonStudent> students;

  bool get open => status == 'Scheduled';
  int get markedCount => students.where((s) => s.attendance != null).length;

  LessonStep step(DateTime now) {
    if (status == 'Cancelled') return LessonStep.cancelled;
    if (status == 'Completed') return LessonStep.completed;
    if (now.isBefore(startsAt)) return LessonStep.upcoming;
    if (now.isBefore(endsAt)) return LessonStep.running;
    return markedCount < students.length || students.isEmpty ? LessonStep.needsAttendance : LessonStep.needsCompletion;
  }
}

/// A past lesson nobody was marked in, as the overview lists it.
@immutable
class WaitingLesson {
  WaitingLesson(Json j) : id = '${j['id']}', courseName = '${j['courseName'] ?? ''}', groupName = asText(j['groupName']), startsAt = asTime(j['startsAt'])!;
  final String id, courseName;
  final String? groupName;
  final DateTime startsAt;
}

/// The calendar day of a moment in Turkey.
DateTime dayOf(DateTime moment) {
  final t = istanbul(moment);
  return DateTime.utc(t.year, t.month, t.day);
}

const _statusNumbers = {'Present': 1, 'Absent': 2, 'Excused': 3, 'Late': 4};
const _problems = {
  'Attendance.LessonNotStarted': 'Ders henüz başlamadı; yoklama ders başlayınca alınır.',
  'Attendance.LessonClosed': 'Ders tamamlanmış ya da iptal edilmiş; yoklama değiştirilemez.',
  'Attendance.ConcurrentUpdate': 'Aynı anda başka bir değişiklik yapıldı. Tekrar deneyin.',
  'Attendance.ParticipantsChanged': 'Dersin öğrenci listesi değişti. Listeyi aşağı çekip yenileyin, sonra tekrar kaydedin.',
  'Lesson.NotScheduled': 'Ders zaten tamamlanmış ya da iptal edilmiş.',
  'Lesson.NotEnded': 'Ders henüz bitmedi; bitiş saatinden sonra tamamlayabilirsiniz.',
  'Lesson.AttendanceIncomplete': 'Dersi tamamlamadan önce bütün öğrencilerin yoklamasını işaretleyin.',
  'Lesson.ConcurrentUpdate': 'Aynı anda başka bir değişiklik yapıldı. Tekrar deneyin.',
  'Finance.PackageExpired': 'Bir öğrencinin ders paketinin süresi dolmuş. Ders, kurum paketi yenileyince tamamlanabilir.',
  'Finance.PackageInsufficient': 'Bir öğrencinin ders paketinde hak kalmamış. Ders, kurum paketi yenileyince tamamlanabilir.',
};

final lessonApiProvider = Provider<LessonApi>((ref) => LessonApi(ref.read(apiProvider)));

/// Nothing here is kept on the phone: it is other people's children.
class LessonApi {
  LessonApi(this._api);
  final Api _api;
  static String base(String workspaceId) => '/api/course-management/v1/workspaces/$workspaceId';

  Future<List<Lesson>> ofDay(String workspaceId, DateTime day) async {
    final start = DateTime.utc(day.year, day.month, day.day).subtract(const Duration(hours: 3));
    final raw = await _api.get('${base(workspaceId)}/lessons',
        query: {'from': start.toIso8601String(), 'to': start.add(const Duration(days: 1)).toIso8601String()});
    return [for (final j in asMaps(raw)) Lesson(j)];
  }

  Future<List<WaitingLesson>> waiting(String workspaceId) async =>
      [for (final j in asMaps(asMap(await _api.get('${base(workspaceId)}/overview'))?['lessonsWaitingForAttendance'])) WaitingLesson(j)];

  /// All of [marks] (student id to a key of attendanceLabels) is saved, or none of it.
  Future<void> saveAttendance(String workspaceId, String lessonId, Map<String, String> marks) => explained<dynamic>(_problems, () => _api.put(
      '${base(workspaceId)}/lessons/$lessonId/attendance',
      {'items': [for (final m in marks.entries) {'studentId': m.key, 'status': _statusNumbers[m.value]}]}));

  Future<void> complete(String workspaceId, String lessonId) => explained<dynamic>(_problems, () => _api.post('${base(workspaceId)}/lessons/$lessonId/complete'));
}

/// The course service answers with a code only: [problems] says it in words.
Future<T> explained<T>(Map<String, String> problems, Future<T> Function() call) async {
  try {
    return await call();
  } on ApiError catch (e) {
    final text = problems[e.code];
    if (text == null) rethrow;
    throw ApiError(text, status: e.status, code: e.code);
  }
}
