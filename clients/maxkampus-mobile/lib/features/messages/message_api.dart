import 'dart:math';

import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api.dart';
import '../../core/json.dart';
import '../../core/session.dart';

const maxMessageLength = 4000;
const maxFileBytes = 10 * 1024 * 1024;
const fileExtensions = ['pdf', 'jpg', 'jpeg', 'png'];

const _problems = {
  'Message.InvalidBody': 'Mesaj boş olamaz ve en fazla 4000 karakter olabilir.',
  'Message.RateLimited': 'Bir saatte en fazla 60 mesaj gönderebilirsiniz; biraz sonra yeniden deneyin.',
  'Message.RequestConflict': 'Mesaj iki kez gönderilmeye çalışıldı; yazışmayı yenileyin.',
  'Message.UnsupportedFile': 'Yalnızca PDF, JPG veya PNG dosyası gönderebilirsiniz.',
  'AssignmentAttachment.Rejected': 'Dosya güvenlik taramasından geçemedi; gönderilmedi.',
  'AssignmentAttachment.InvalidFile': 'Dosya bozuk ya da uzantısıyla uyuşmuyor.',
};

/// The sentence for a failed message call, in the guardian's words.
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
  Conversation(Json j)
      : id = '${j['id']}', institution = j['kind'] == 'InstitutionGuardian', workspaceName = '${j['workspaceName'] ?? ''}',
        studentName = '${j['studentName'] ?? ''}', teacherName = asText(j['teacherName']), lastMessageAt = asTime(j['lastMessageAt']),
        unread = j['unread'] == true;
  final String id, workspaceName, studentName;
  final bool institution, unread;
  final String? teacherName;
  final DateTime? lastMessageAt;

  /// Who the guardian writes with: the institution, or a named teacher.
  String get counterpart => institution ? workspaceName : '${teacherName ?? 'Öğretmen'} (öğretmen)';
}

@immutable
class Message {
  Message(Json j)
      : id = '${j['id']}', senderName = '${j['senderName'] ?? ''}', mine = j['mine'] == true, body = '${j['body'] ?? ''}',
        sentAt = asTime(j['sentAt']), file = switch (asMap(j['attachment'])) {
          final a? => (id: '${a['id']}', name: '${a['fileName'] ?? 'dosya'}', type: '${a['contentType'] ?? 'application/octet-stream'}',
              size: asInt(a['sizeBytes']) ?? 0),
          null => null,
        };
  final String id, senderName, body;
  final bool mine;
  final DateTime? sentAt;
  final ({String id, String name, String type, int size})? file;
}

@immutable
class Thread {
  Thread(Json j)
      : conversation = Conversation(asMap(j['conversation']) ?? const {}),
        messages = [for (final m in asMaps(j['messages'])) Message(m)],
        reviews = [for (final r in asMaps(j['reviews'])) (viewer: '${r['viewerName'] ?? ''}', at: asTime(r['accessedAt']))],
        otherSideReadAt = asTime(j['otherSideReadAt']), canWrite = j['canWrite'] != false;
  final Conversation conversation;
  final List<Message> messages;
  final List<({String viewer, DateTime? at})> reviews;
  final DateTime? otherSideReadAt;
  final bool canWrite;

  /// Read receipt under the guardian's last message; null when there is none.
  String? get receipt {
    final last = messages.lastWhere((m) => m.mine, orElse: () => Message(const {}));
    if (!last.mine || last.sentAt == null) return null;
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

/// Conversations with the institution or a teacher about one child (veli planı Aşama 5–6).
class MessageApi {
  const MessageApi(this.api);
  final Api api;
  static const base = '/api/course-management/v1/me/guardian';
  static String _id(String id) => Uri.encodeComponent(id);

  Future<List<Conversation>> conversations() async => [for (final c in asMaps(await api.get('$base/conversations'))) Conversation(c)];
  Future<int> unread() async => (await conversations()).where((c) => c.unread).length;
  Future<Thread> thread(String id) async => Thread(asMap(await api.get('$base/conversations/${_id(id)}')) ?? const {});
  Future<List<Target>> targets(String child) async => [for (final t in asMaps(await api.get('$base/children/${_id(child)}/message-targets'))) Target(t)];

  Future<Thread> start({required String id, required String messageId, required String child, required Target target, required String body}) async =>
      Thread(asMap(await api.post('$base/conversations', {'id': id, 'messageId': messageId, 'studentId': child,
        'kind': target.institution ? 2 : 1, 'teacherUserId': target.teacherUserId, 'body': body})) ?? const {});

  Future<Thread> send(String conversation, {required String id, required String body}) async =>
      Thread(asMap(await api.post('$base/conversations/${_id(conversation)}/messages', {'id': id, 'body': body})) ?? const {});

  /// A PDF or picture as its own message; 404 while files in messages are switched off.
  Future<Thread> sendFile(String conversation, {required String id, required String name, required Uint8List bytes, void Function(double)? onProgress}) async =>
      Thread(asMap(await api.postBytes('$base/conversations/${_id(conversation)}/files', bytes, contentType: uploadContentType(name),
          query: {'id': id, 'fileName': name}, onProgress: onProgress)) ?? const {});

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

final messageApiProvider = Provider<MessageApi>((ref) => MessageApi(ref.read(apiProvider)));
