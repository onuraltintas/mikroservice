import 'package:dio/dio.dart' show CancelToken;
import 'package:flutter/foundation.dart';

import '../../core/api.dart';
import '../../core/json.dart';
import '../assignments/assignment_api.dart' show ReadyFile;

const maxMessageFiles = 5, maxMessageLength = 4000;

String _role(dynamic role) => switch (role) { 'Teacher' => 'Öğretmen', 'Institution' => 'Kurum', 'Parent' => 'Veli', 'Student' => 'Öğrenci', _ => '' };

/// Someone the user may write to; a parent writes about one child.
@immutable
class Contact {
  const Contact(this.userId, this.name, this.role, this.studentId, this.studentName, this.conversationId);
  final String userId, name, role, studentId, studentName;
  final String? conversationId;
  factory Contact.fromJson(Json j) =>
      Contact('${j['userId']}', '${j['name']}', _role(j['role']), '${j['studentId']}', '${j['studentName'] ?? ''}', asText(j['conversationId']));
}

@immutable
class Conversation {
  const Conversation({required this.id, required this.name, required this.role, required this.studentName, required this.lastAt, this.preview, required this.unread, required this.canSend});
  final String id, name, role, studentName;
  final DateTime? lastAt;
  final String? preview;
  final int unread;
  final bool canSend;
  factory Conversation.fromJson(Json j) => Conversation(id: '${j['id']}', name: '${j['otherName'] ?? ''}', role: _role(j['otherRole']), studentName: '${j['studentName'] ?? ''}',
      lastAt: asTime(j['lastMessageAt']), preview: asText(j['lastMessagePreview']), unread: asInt(j['unreadCount']) ?? 0, canSend: j['canSend'] == true);
}

@immutable
class ConversationPage {
  const ConversationPage(this.items, this.total);
  final List<Conversation> items;
  final int total;
  factory ConversationPage.fromJson(dynamic raw) {
    final j = dataOf(raw);
    return ConversationPage([for (final c in asMaps(j['items'])) Conversation.fromJson(c)], asInt(j['totalCount']) ?? 0);
  }
}

@immutable
class MessageFile {
  const MessageFile(this.id, this.name, this.contentType, this.size);
  final String id, name, contentType;
  final int size;
  factory MessageFile.fromJson(Json j) => MessageFile('${j['id']}', asText(j['fileName']) ?? 'Dosya', asText(j['contentType']) ?? 'application/octet-stream', asInt(j['sizeBytes']) ?? 0);
}

@immutable
class Message {
  const Message({required this.id, required this.sender, required this.mine, required this.body, required this.sentAtRaw, required this.sentAt, required this.read, required this.files});

  /// [sentAtRaw] goes back to the server as it came, to ask for older messages.
  final String id, sender, body, sentAtRaw;
  final bool mine, read;
  final DateTime sentAt;
  final List<MessageFile> files;
  factory Message.fromJson(Json j) => Message(id: '${j['id']}', sender: '${j['senderName'] ?? ''}', mine: j['mine'] == true, body: '${j['body'] ?? ''}', sentAtRaw: '${j['sentAt']}',
      sentAt: asTime(j['sentAt']) ?? DateTime.now().toUtc(), read: j['readByOther'] == true, files: [for (final f in asMaps(j['attachments'])) MessageFile.fromJson(f)]);
}

@immutable
class MessageThread {
  const MessageThread(this.conversation, this.messages, this.hasOlder, this.reviewedAt);
  final Conversation conversation;
  final List<Message> messages;
  final bool hasOlder;

  /// When the institution last read this conversation; both sides are told.
  final DateTime? reviewedAt;
  factory MessageThread.fromJson(dynamic raw) {
    final j = dataOf(raw), c = asMap(j['conversation']);
    if (c == null) throw const ApiError('Yazışma okunamadı.', status: 500);
    return MessageThread(Conversation.fromJson(c), [for (final m in asMaps(j['messages'])) Message.fromJson(m)], j['hasOlder'] == true, asTime(j['lastInstitutionReviewAt']));
  }
}

class MessageApi {
  const MessageApi(this.api);
  final Api api;
  static const base = '/api/coaching/messages';
  static String threadPath(String id) => '$base/conversations/$id';

  Future<List<Contact>> contacts() async => [for (final c in asMaps(await api.get('$base/contacts'))) Contact.fromJson(c)];
  Future<ConversationPage> list(int page) async => ConversationPage.fromJson(await api.get('$base/conversations', query: {'pageNumber': page, 'pageSize': 20}));
  Future<String> start(Contact c) async => Conversation.fromJson(dataOf(await api.post('$base/conversations', {'otherUserId': c.userId, 'studentId': c.studentId}))).id;

  /// Asking for the newest page marks the conversation as read.
  Future<MessageThread> thread(String id, {String? before}) async => MessageThread.fromJson(await api.get(threadPath(id), query: before == null ? null : {'before': before}));
  Future<void> send(String id, String body, List<String> files) => api.post('${threadPath(id)}/messages', {'body': body, 'attachmentIds': files});
  Future<MessageFile> upload(String id, ReadyFile f, void Function(double) onProgress, CancelToken cancel) async => MessageFile.fromJson(dataOf(
      await api.postBytes('${threadPath(id)}/attachments', f.bytes, query: {'fileName': f.name}, contentType: f.contentType, onProgress: onProgress, cancel: cancel)));
  Future<Uint8List> file(String id, String fileId) => api.getBytes('${threadPath(id)}/attachments/$fileId');
  Future<int> unread() async => asInt(dataOf(await api.get('$base/unread-count'))['count']) ?? 0;
}
