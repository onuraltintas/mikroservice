import 'package:crypto/crypto.dart';
import 'package:dio/dio.dart' show CancelToken;
import 'package:flutter/foundation.dart';

import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/files.dart';
import '../../core/json.dart';

const maxFileBytes = 10 * 1024 * 1024, maxTotalBytes = 50 * 1024 * 1024, maxFiles = 10;

enum WorkState { cancelled, graded, submitted, closed, overdue, open }

/// The state shown to the student; the order matters (a graded assignment is not "late").
(WorkState, String) workStateOf({required String assignmentStatus, required String status, required bool submitted, required DateTime dueDate, DateTime? now}) {
  final at = (now ?? DateTime.now()).toUtc();
  if (assignmentStatus == 'Cancelled') return (WorkState.cancelled, 'İptal edildi');
  if (status == 'Graded') return (WorkState.graded, 'Değerlendirildi');
  if (submitted) return (WorkState.submitted, 'Teslim edildi');
  if (assignmentStatus == 'Completed') return (WorkState.closed, 'Kapandı');
  if (dueDate.isBefore(at)) return (WorkState.overdue, 'Gecikti');
  DateTime day(DateTime t) { final d = istanbul(t); return DateTime.utc(d.year, d.month, d.day); }
  final days = day(dueDate).difference(day(at)).inDays;
  return (WorkState.open, switch (days) { 0 => 'Bugün', 1 => 'Yarın', _ => '$days gün kaldı' });
}

@immutable
class AssignmentItem {
  const AssignmentItem({required this.id, required this.title, this.subject, required this.dueDate, required this.state, required this.stateLabel, this.score, this.maxScore, this.feedback});
  final String id, title, stateLabel;
  final String? subject, feedback;
  final DateTime dueDate;
  final WorkState state;
  final double? score, maxScore;

  factory AssignmentItem.fromJson(Json j) {
    final due = asTime(j['dueDate']) ?? DateTime.now().toUtc();
    final status = '${j['status'] ?? ''}';
    final (state, label) = workStateOf(assignmentStatus: '${j['assignmentStatus'] ?? 'Active'}', status: status,
        submitted: status == 'Submitted' || j['submittedAt'] != null, dueDate: due);
    return AssignmentItem(id: '${j['id']}', title: '${j['title'] ?? ''}', subject: asText(j['subject']), dueDate: due, state: state, stateLabel: label,
        score: asDouble(j['score']), maxScore: asDouble(j['maxScore']), feedback: asText(j['teacherFeedback']));
  }
}

@immutable
class AssignmentPage {
  const AssignmentPage(this.items, this.page, this.totalPages);
  final List<AssignmentItem> items;
  final int page, totalPages;
  factory AssignmentPage.fromJson(dynamic raw) {
    final j = asMap(raw) ?? const {};
    return AssignmentPage([for (final x in asMaps(j['items'])) AssignmentItem.fromJson(x)], asInt(j['pageNumber']) ?? 1, asInt(j['totalPages']) ?? 1);
  }
}

@immutable
class WorkFile {
  const WorkFile({required this.id, required this.name, required this.contentType, required this.size, required this.status});
  final String id, name, contentType, status;
  final int size;
  bool get clean => status == 'Clean';
  /// Counts against the limits; a rejected file does not.
  bool get live => status != 'Rejected';
  factory WorkFile.fromJson(Json j) => WorkFile(id: '${j['id']}', name: '${j['originalFileName'] ?? 'Dosya'}',
      contentType: '${j['contentType'] ?? 'application/octet-stream'}', size: asInt(j['sizeBytes']) ?? 0, status: '${j['status'] ?? ''}');
}

@immutable
class AssignmentDetail {
  const AssignmentDetail({required this.id, required this.title, this.description, this.subject, this.book, required this.dueDate, this.minutes, this.maxScore,
      required this.status, required this.ownStatus, this.submittedAt, this.score, this.feedback, this.note, required this.files, required this.instructions});
  final String id, title, status, ownStatus;
  final String? description, subject, book, feedback, note;
  final DateTime dueDate;
  final DateTime? submittedAt;
  final int? minutes;
  final double? score, maxScore;
  final List<WorkFile> files, instructions;

  bool get submitted => ownStatus == 'Submitted' || ownStatus == 'Graded' || submittedAt != null;
  bool get canWork => status == 'Active' && ownStatus != 'Graded' && ownStatus.isNotEmpty;
  bool get late => dueDate.isBefore(DateTime.now().toUtc());
  (WorkState, String) get state => workStateOf(assignmentStatus: status, status: ownStatus, submitted: submitted, dueDate: dueDate);

  factory AssignmentDetail.fromJson(dynamic raw, String me) {
    final j = asMap(raw);
    if (j == null) throw const ApiError('Ödev bilgisi okunamadı.');
    final own = asMaps(j['assignedStudents']).where((s) => '${s['studentId']}'.toLowerCase() == me.toLowerCase()).firstOrNull ?? const <String, dynamic>{};
    String? range(String label, dynamic from, dynamic to) {
      final a = asInt(from), b = asInt(to);
      if (a == null && b == null) return null;
      return a == null || b == null || a == b ? '$label ${a ?? b}' : '$label $a–$b';
    }
    final book = [asText(j['bookTitle']), asText(j['bookChapter']), range('sayfa', j['bookStartPage'], j['bookEndPage']),
      range('soru', j['bookStartQuestion'], j['bookEndQuestion'])].whereType<String>().join(', ');
    return AssignmentDetail(id: '${j['id']}', title: '${j['title'] ?? ''}', description: asText(j['description']), subject: asText(j['subject']),
        book: book.isEmpty ? null : book, dueDate: asTime(j['dueDate']) ?? DateTime.now().toUtc(), minutes: asInt(j['estimatedDurationMinutes']), maxScore: asDouble(j['maxScore']),
        status: '${j['status'] ?? ''}', ownStatus: '${own['status'] ?? ''}', submittedAt: asTime(own['lastSubmittedAt']) ?? asTime(own['submittedAt']),
        score: asDouble(own['score']), feedback: asText(own['teacherFeedback']), note: asText(own['studentNote']),
        files: [for (final f in asMaps(own['attachments'])) WorkFile.fromJson(f)], instructions: [for (final f in asMaps(j['instructionAttachments'])) WorkFile.fromJson(f)]);
  }
}

/// A file that is ready to send: the content decides the type of a picture, not the name the phone gave it.
@immutable
class ReadyFile {
  const ReadyFile(this.name, this.contentType, this.bytes);
  final String name, contentType;
  final Uint8List bytes;

  static const _types = {'jpg': 'image/jpeg', 'jpeg': 'image/jpeg', 'png': 'image/png', 'webp': 'image/webp', 'pdf': 'application/pdf',
    'doc': 'application/msword', 'docx': 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'};

  static String? _imageExtension(Uint8List b) {
    bool at(int i, List<int> sign) => b.length >= i + sign.length && [for (var k = 0; k < sign.length; k++) b[i + k] == sign[k]].every((x) => x);
    if (at(0, const [0xFF, 0xD8, 0xFF])) return 'jpg';
    if (at(0, const [0x89, 0x50, 0x4E, 0x47])) return 'png';
    if (at(0, const [0x52, 0x49, 0x46, 0x46]) && at(8, const [0x57, 0x45, 0x42, 0x50])) return 'webp';
    return null;
  }

  /// Throws an [ApiError] with the reason when the file cannot be sent.
  factory ReadyFile.from(PickedWork work, int number, {String prefix = 'odev'}) {
    final plain = work.name.split(RegExp(r'[\\/]')).last.trim();
    final dot = plain.lastIndexOf('.');
    // The photo picker names files itself (scaled_1000000032.png); the teacher gets a readable name instead.
    final named = (dot > 0 ? plain.substring(0, dot) : plain).replaceFirst(RegExp('^scaled_'), '');
    final base = RegExp(r'^(\d+|image_picker.*)$').hasMatch(named) ? '' : named;
    var ext = dot > 0 ? plain.substring(dot + 1).toLowerCase() : '';
    final image = _imageExtension(work.bytes);
    if (image != null && _types[ext] != _types[image]) ext = image;
    final type = _types[ext];
    if (type == null || (type.startsWith('image/') && image == null)) {
      throw ApiError('“$plain” eklenemez. Fotoğraf (JPG, PNG, WEBP), PDF ya da Word dosyası seç.');
    }
    if (work.bytes.isEmpty) throw ApiError('“$plain” boş görünüyor. Başka bir dosya seç.');
    if (work.bytes.length > maxFileBytes) throw ApiError('“$plain” 10 MB’tan büyük. Daha küçük bir dosya seç.');
    final stem = work.fromCamera || base.isEmpty ? '$prefix-$number' : (base.length > 120 ? base.substring(0, 120) : base);
    return ReadyFile('$stem.$ext', type, work.bytes);
  }
}

/// Why adding [bytes] more is refused, or null.
String? limitProblem({required int count, required int totalBytes, required int bytes}) {
  if (count >= maxFiles) return 'En fazla 10 dosya ekleyebilirsin.';
  if (totalBytes + bytes > maxTotalBytes) return 'Dosyaların toplamı 50 MB’ı geçemez.';
  return null;
}

String assignmentMessage(ApiError e) {
  final known = switch (e.code) {
    'Attachment.NotClean' || 'Attachment.NotAvailable' => 'Dosyalar hâlâ kontrol ediliyor. Biraz sonra tekrar dene.',
    'Attachment.Locked' || 'Assignment.AlreadyGraded' => 'Ödevin değerlendirildi, artık değiştirilemez.',
    'Attachment.LimitReached' => 'En fazla 10 dosya, toplam 50 MB ekleyebilirsin.',
    'Assignment.NotAcceptingStudentWork' => 'Bu ödev teslime kapalı.',
    'Attachment.Rejected' => 'Dosya güvenlik kontrolünden geçmedi. Başka bir dosya seç.',
    'Attachment.ScannerUnavailable' => 'Dosya kontrolü şu an yapılamıyor. Birkaç dakika sonra tekrar dene.',
    _ => null,
  };
  if (known != null) return known;
  if (e.temporary || RegExp('[çğıöşüÇĞİÖŞÜ]').hasMatch(e.message)) return e.message;
  return 'İşlem tamamlanamadı. Biraz sonra tekrar dene.';
}

class AssignmentApi {
  const AssignmentApi(this.api, this.me);
  final Api api;
  final String me;

  String _own(String id) => '/api/assignments/$id/students/$me/attachments';

  Future<dynamic> list(String? status, int page) => api.get('/api/assignments/student/$me', query: {'pageNumber': page, 'pageSize': 25, 'status': ?status});
  Future<dynamic> detail(String id) => api.get('/api/assignments/$id');

  /// Step 1: the server reserves a place for the file.
  Future<String> reserve(String id, ReadyFile f) async => '${(await api.post(_own(id), {'assignmentId': id, 'studentId': me, 'fileName': f.name,
      'contentType': f.contentType, 'sizeBytes': f.bytes.length, 'sha256': sha256.convert(f.bytes).toString()}) as Map)['attachmentId']}';

  /// Step 2: the content itself.
  Future<void> send(String id, String attachmentId, ReadyFile f, void Function(double) onProgress, [CancelToken? cancel]) => api.putBytes('${_own(id)}/$attachmentId/content', f.bytes,
      contentType: f.contentType, headers: {'X-Content-SHA256': sha256.convert(f.bytes).toString()}, onProgress: onProgress, cancel: cancel);

  Future<void> remove(String id, String attachmentId) => api.delete('${_own(id)}/$attachmentId');
  Future<void> submit(String id, String? note) => api.post('/api/assignments/$id/submit', {'assignmentId': id, 'studentId': me, 'studentNote': note});
  Future<Uint8List> ownContent(String id, String attachmentId) => api.getBytes('${_own(id)}/$attachmentId/content');
  Future<Uint8List> teacherContent(String id, String attachmentId) => api.getBytes('/api/assignments/$id/instruction-attachments/$attachmentId/content');
}
