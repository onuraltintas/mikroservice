import 'dart:math';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../core/view.dart';

const maxMessageLength = 4000;
const maxFileBytes = 10 * 1024 * 1024;
const fileExtensions = ['pdf', 'jpg', 'jpeg', 'png'];

const _problems = {
  'Message.GuardianNoAccount': 'Bu velinin maxkampüs hesabı yok; önce panelden davet edilmesi gerekir.',
  'Message.CannotWrite': 'Bu öğrenciye artık ders vermediğiniz için bu yazışmaya yazamazsınız.',
  'Message.InvalidBody': 'Mesaj boş olamaz ve en fazla 4000 karakter olabilir.',
  'Message.RateLimited': 'Bir saatte en fazla 60 mesaj gönderebilirsiniz; biraz sonra yeniden deneyin.',
  'Message.RequestConflict': 'Mesaj iki kez gönderilmeye çalışıldı; yazışmayı yenileyin.',
  'Message.UnsupportedFile': 'Yalnızca PDF, JPG veya PNG dosyası gönderebilirsiniz.',
  'AssignmentAttachment.Rejected': 'Dosya güvenlik taramasından geçemedi; gönderilmedi.',
  'AssignmentAttachment.InvalidFile': 'Dosya bozuk ya da uzantısıyla uyuşmuyor.',
};

/// The sentence for a failed message call.
String messageProblem(ApiError e) => switch (e.status) {
      413 => 'Dosya en fazla 10 MB olabilir.',
      503 => 'Dosya şu an gönderilemiyor; biraz sonra yeniden deneyin.',
      _ => _problems[e.code] ?? e.message,
    };

/// Why a file cannot be sent, checked before upload; null when it can.
String? fileCheck(String name, int size) {
  final ext = name.contains('.') ? name.split('.').last.toLowerCase() : '';
  if (!fileExtensions.contains(ext)) return _problems['Message.UnsupportedFile'];
  if (size == 0) return 'Dosya boş.';
  return size > maxFileBytes ? 'Dosya en fazla 10 MB olabilir.' : null;
}

/// The type the server expects for the file's extension.
String uploadContentType(String name) => switch (name.split('.').last.toLowerCase()) {
      'pdf' => 'application/pdf',
      'png' => 'image/png',
      _ => 'image/jpeg',
    };

/// "dosya.pdf · 240 KB"
String fileLabel(String name, int size) => '$name · ${size >= 1024 * 1024 ? '${(size / 1024 / 1024).toStringAsFixed(1).replaceFirst('.', ',')} MB' : '${max(1, (size / 1024).round())} KB'}';

final _random = Random.secure();

/// A random id, so a message sent again after a lost answer is not stored twice.
String newId() {
  final b = List<int>.generate(16, (_) => _random.nextInt(256));
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  final h = b.map((x) => x.toRadixString(16).padLeft(2, '0')).join();
  return '${h.substring(0, 8)}-${h.substring(8, 12)}-${h.substring(12, 16)}-${h.substring(16, 20)}-${h.substring(20)}';
}

@immutable
class Conversation {
  Conversation(Json j, {this.staff = false})
      : id = '${j['id']}', institution = j['kind'] == 'InstitutionGuardian', workspaceName = '${j['workspaceName'] ?? ''}',
        studentName = '${j['studentName'] ?? ''}', teacherName = asText(j['teacherName']), lastMessageAt = asTime(j['lastMessageAt']),
        guardianName = asText(j['guardianName']) ?? 'Veli', reviewOnly = j['reviewOnly'] == true, unread = j['unread'] == true;
  final String id, workspaceName, studentName, guardianName;

  /// [staff]: read from the institution's side. [reviewOnly]: a teacher's, which the owner opens in the web panel with a reason.
  final bool institution, unread, staff, reviewOnly;
  final String? teacherName;
  final DateTime? lastMessageAt;

  /// The other side: the guardian for staff; the institution or a named teacher for a guardian.
  String get counterpart => staff ? guardianName : institution ? workspaceName : '${teacherName ?? 'Öğretmen'} (öğretmen)';
}

@immutable
class Message {
  /// [staff]: in the institution's shared inbox a colleague's message is also on this side.
  Message(Json j, {bool staff = false})
      : id = '${j['id']}', senderName = '${j['senderName'] ?? ''}', mine = j['mine'] == true, ours = j['mine'] == true || staff && j['side'] == 'Staff', body = '${j['body'] ?? ''}',
        sentAt = asTime(j['sentAt']), file = switch (asMap(j['attachment'])) {
          final a? => (id: '${a['id']}', name: '${a['fileName'] ?? 'dosya'}', type: '${a['contentType'] ?? 'application/octet-stream'}',
              size: asInt(a['sizeBytes']) ?? 0),
          null => null,
        };
  final String id, senderName, body;
  final bool mine, ours;
  final DateTime? sentAt;
  final ({String id, String name, String type, int size})? file;
}

@immutable
class Thread {
  Thread(Json j, {bool staff = false})
      : conversation = Conversation(asMap(j['conversation']) ?? const {}, staff: staff),
        messages = [for (final m in asMaps(j['messages'])) Message(m, staff: staff)],
        reviews = [for (final r in asMaps(j['reviews'])) (viewer: '${r['viewerName'] ?? ''}', at: asTime(r['accessedAt']))],
        otherSideReadAt = asTime(j['otherSideReadAt']), canWrite = j['canWrite'] != false;
  final Conversation conversation;
  final List<Message> messages;
  final List<({String viewer, DateTime? at})> reviews;
  final DateTime? otherSideReadAt;
  final bool canWrite;

  /// Read receipt under this side's last message; null when there is none.
  String? get receipt {
    final last = messages.lastWhere((m) => m.ours, orElse: () => Message(const {}));
    if (!last.ours || last.sentAt == null) return null;
    final read = otherSideReadAt;
    return read != null && !read.isBefore(last.sentAt!) ? 'Okundu' : 'Henüz okunmadı';
  }
}

@immutable
class Target {
  Target(Json j) : institution = j['kind'] == 'InstitutionGuardian', teacherUserId = asText(j['teacherUserId']), name = '${j['name'] ?? ''}';
  final bool institution;
  final String? teacherUserId;
  final String name;
  String get label => institution ? '$name (kurum)' : '$name (öğretmen)';
}

/// A guardian the staff member may write to.
@immutable
class StaffTarget {
  StaffTarget(Json j)
      : guardianId = '${j['guardianId']}', name = '${j['name'] ?? 'Veli'}', relationship = asText(j['relationship']), hasAccount = j['hasAccount'] == true,
        asTeacher = j['asTeacher'] == true, asInstitution = j['asInstitution'] == true;
  final String guardianId, name;
  final String? relationship;
  final bool hasAccount, asTeacher, asInstitution;
  String get label => switch (relationship) {
        'Mother' => '$name (annesi)', 'Father' => '$name (babası)', 'LegalGuardian' => '$name (yasal vasisi)', _ => name };
}

@immutable
class Student {
  Student(Json j) : id = '${j['id']}', name = '${j['displayName'] ?? ''}', active = j['isActive'] != false;
  final String id, name;
  final bool active;
}

/// Conversations about one student, from the guardian's side or, with a [workspaceId], from the institution's
/// (veli planı Aşama 5–6, mobil personel planı M4).
class MessageApi {
  const MessageApi(this.api, {this.workspaceId});
  final Api api;
  final String? workspaceId;
  static const _root = '/api/course-management/v1';
  bool get staff => workspaceId != null;
  String get base => staff ? '$_root/workspaces/$workspaceId' : '$_root/me/guardian';
  Thread _thread(dynamic raw) => Thread(asMap(raw) ?? const {}, staff: staff);
  static String _id(String id) => Uri.encodeComponent(id);

  Future<List<Conversation>> conversations() async => [for (final c in asMaps(await api.get('$base/conversations'))) Conversation(c, staff: staff)];
  Future<int> unread() async => (await conversations()).where((c) => c.unread).length;
  Future<Thread> thread(String id) async => _thread(await api.get('$base/conversations/${_id(id)}'));
  Future<List<Target>> targets(String child) async => [for (final t in asMaps(await api.get('$base/children/${_id(child)}/message-targets'))) Target(t)];

  Future<Thread> start({required String id, required String messageId, required String child, required Target target, required String body}) async =>
      _thread(await api.post('$base/conversations', {'id': id, 'messageId': messageId, 'studentId': child,
        'kind': target.institution ? 2 : 1, 'teacherUserId': target.teacherUserId, 'body': body}));

  /// The students the staff member may write about: a teacher's own, or everyone for the owner.
  Future<List<Student>> students() async {
    const page = 200;
    final found = <String, Student>{};
    for (var skip = 0; ; skip += page) {
      final rows = asMaps(await api.get('$base/students', query: {'skip': skip, 'take': page}));
      for (final j in rows) { final s = Student(j); if (s.active) found[s.id] = s; }
      if (rows.length < page) return found.values.toList();
    }
  }

  Future<List<StaffTarget>> staffTargets(String student) async => [for (final t in asMaps(await api.get('$base/students/${_id(student)}/message-targets'))) StaffTarget(t)];

  /// An existing conversation with the same guardian is continued.
  Future<Thread> startAsStaff({required String id, required String messageId, required String student, required String guardian, required bool asInstitution, required String body}) async =>
      _thread(await api.post('$base/conversations', {'id': id, 'messageId': messageId, 'studentId': student, 'guardianId': guardian, 'kind': asInstitution ? 2 : 1, 'body': body}));

  Future<Thread> send(String conversation, {required String id, required String body}) async =>
      _thread(await api.post('$base/conversations/${_id(conversation)}/messages', {'id': id, 'body': body}));

  /// A PDF or picture as its own message; 404 while files in messages are switched off.
  Future<Thread> sendFile(String conversation, {required String id, required String name, required Uint8List bytes, void Function(double)? onProgress}) async =>
      _thread(await api.postBytes('$base/conversations/${_id(conversation)}/files', bytes, contentType: uploadContentType(name),
          query: {'id': id, 'fileName': name}, onProgress: onProgress));

  Future<Uint8List> file(String conversation, String attachment) => api.getBytes('$base/conversations/${_id(conversation)}/files/${_id(attachment)}');

  /// Whether the server lets messages carry files.
  Future<bool> filesEnabled() async {
    try {
      final f = asMap(await api.get('/api/course-management/v1/features'));
      return f?['messageAttachments'] == true;
    } on ApiError {
      return false;
    }
  }
}

/// The conversations of the pages on the screen. A page keeps the one it was opened with.
final messageApiProvider = Provider<MessageApi>((ref) => MessageApi(ref.read(apiProvider), workspaceId: ref.watch(viewProvider.select((v) => v.workspace?.id))));
