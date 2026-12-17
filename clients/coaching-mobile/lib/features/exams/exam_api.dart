import 'dart:math';

import 'package:flutter/foundation.dart';

import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';

const examConflictMessage = 'Sonuç değişmiş. Güncel hali yüklendi.';

/// Net of one section: wrong answers cancel correct ones; a divisor of 0 means they cost nothing.
/// Rounded to hundredths, halves away from zero, as the server does.
double netOf(int correct, int wrong, int divisor) {
  if (divisor == 0) return correct.toDouble();
  final top = (correct * divisor - wrong) * 100;
  final whole = top.abs() ~/ divisor, rest = top.abs() % divisor;
  final hundredths = whole + (rest * 2 >= divisor ? 1 : 0);
  return (top < 0 ? -hundredths : hundredths) / 100;
}

@immutable
class ExamSection {
  const ExamSection(this.code, this.name, this.questions);
  final String code, name;
  final int questions;
}

@immutable
class ExamProfile {
  const ExamProfile(this.code, this.name, this.divisor, this.sections);
  final String code, name;
  final int divisor;
  final List<ExamSection> sections;
  factory ExamProfile.fromJson(Json j) => ExamProfile('${j['code']}', '${j['name']}', asInt(j['wrongAnswerDivisor']) ?? 0,
      [for (final s in asMaps(j['sections'])) ExamSection('${s['code']}', '${s['name']}', asInt(s['questionCount']) ?? 0)]);

  String get examType => switch (code) {
        'LGS' => 'LGS',
        'AGS' => 'AGS',
        'YDS_EN' => 'YDS',
        _ when code.startsWith('OABT_') => 'AGS',
        _ when code.startsWith('YOKDIL_') => 'YOKDIL',
        _ => 'YKS',
      };
  int get maxScore => examType == 'LGS' || examType == 'YKS' ? 500 : 100;
}

@immutable
class SectionResult {
  const SectionResult(this.name, this.questions, this.correct, this.wrong, this.empty, this.net);
  final String name;
  final int questions, correct, wrong, empty;
  final double net;
}

@immutable
class ExamRow {
  const ExamRow({required this.id, required this.source, required this.title, required this.date, this.examName, this.net, this.score, required this.maxScore, required this.sections, this.rank, this.participants});
  final String id, source, title;
  final DateTime date;
  final String? examName;
  final double? net, score;
  final double maxScore;
  final List<SectionResult> sections;
  final int? rank, participants;

  bool get own => source == 'Student';
  String get sourceLabel => switch (source) { 'Student' => 'Ben', 'Teacher' => 'Öğretmen', _ => 'Kurum' };
  String get result => net != null ? '${decimal(net!)} net' : score != null ? '${decimal(score!)} / ${decimal(maxScore)} puan' : 'Puan girilmedi';

  factory ExamRow.fromJson(Json j) => ExamRow(id: '${j['examId']}', source: '${j['source']}', title: '${j['title'] ?? ''}', date: parseDay('${j['examDate']}'),
      examName: asText(j['examName']), net: asDouble(j['net']), score: asDouble(j['score']), maxScore: asDouble(j['maxScore']) ?? 100,
      sections: [for (final s in asMaps(j['sections'])) SectionResult('${s['name']}', asInt(s['questionCount']) ?? 0, asInt(s['correct']) ?? 0, asInt(s['wrong']) ?? 0,
          asInt(s['empty']) ?? 0, asDouble(s['net']) ?? 0)],
      rank: asInt(j['rank']), participants: asInt(j['participants']));
}

@immutable
class ExamTrend {
  const ExamTrend(this.code, this.name, this.points);
  final String code, name;
  /// Oldest first.
  final List<(DateTime, double)> points;
}

@immutable
class ExamOverview {
  const ExamOverview(this.exams, this.trends);
  final List<ExamRow> exams;
  final List<ExamTrend> trends;
  factory ExamOverview.fromJson(dynamic raw) {
    final j = dataOf(raw);
    return ExamOverview([for (final e in asMaps(j['exams'])) ExamRow.fromJson(e)], [
      for (final t in asMaps(j['trends']))
        ExamTrend('${t['examCode']}', '${t['examName']}',
            [for (final p in asMaps(t['points'])) (parseDay('${p['examDate']}'), asDouble(p['net']) ?? 0)]..sort((a, b) => a.$1.compareTo(b.$1))),
    ]);
  }
}

String newKey() {
  final r = Random.secure();
  final b = [for (var i = 0; i < 16; i++) r.nextInt(256)];
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  final h = b.map((x) => x.toRadixString(16).padLeft(2, '0')).join();
  return '${h.substring(0, 8)}-${h.substring(8, 12)}-${h.substring(12, 16)}-${h.substring(16, 20)}-${h.substring(20)}';
}

class ExamApi {
  const ExamApi(this.api);
  final Api api;
  static const overviewPath = '/api/coaching/students/me/exams', profilesPath = '/api/exams/profiles', ownPath = '/api/coaching/study-planning/exams';

  Future<dynamic> overviewRaw() => api.get(overviewPath);
  Future<List<ExamProfile>> profiles() async => [for (final p in asMaps(await api.get(profilesPath))) ExamProfile.fromJson(p)];
  Future<Json> own(String id) async => dataOf(await api.get('$ownPath/$id'));
  Future<void> create(Json exam, String key) => api.post(ownPath, exam, {'Idempotency-Key': key});
  Future<void> replace(String id, Json exam, int version) => api.put('$ownPath/$id', {'exam': exam, 'expectedVersion': version});
  Future<void> remove(String id, int version) => api.delete('$ownPath/$id?expectedVersion=$version');
}
