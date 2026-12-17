import 'dart:async';

import 'package:dio/dio.dart' show CancelToken;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/files.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import '../assignments/assignment_api.dart' show ReadyFile;
import 'message_api.dart';
import 'messages_screen.dart';
import 'unread.dart';

/// A file chosen for the message; [sent] is set once the server has accepted it.
class _Draft {
  _Draft(this.file);
  final ReadyFile file;
  MessageFile? sent;
  String? error;
  double progress = 0;
}

class ThreadScreen extends ConsumerStatefulWidget {
  const ThreadScreen({super.key, required this.id});
  final String id;

  /// Without Firebase, or when the notice is late, an open conversation still shows new messages.
  static const refreshEvery = Duration(seconds: 20);
  @override
  ConsumerState<ThreadScreen> createState() => _ThreadScreenState();
}

class _ThreadScreenState extends ConsumerState<ThreadScreen> with WidgetsBindingObserver {
  final _text = TextEditingController();
  final _files = <_Draft>[];
  final _cancel = CancelToken();
  late final Timer _timer = Timer.periodic(ThreadScreen.refreshEvery, (_) => _quietRefresh());
  late final _api = MessageApi(ref.read(apiProvider));
  MessageThread? _thread;

  /// Newest first.
  List<Message> _messages = const [];
  bool _hasOlder = false, _loadingOlder = false, _sending = false, _uploading = false, _refreshing = false, _visible = true;
  ApiError? _loadError;
  String? _error, _opening;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _timer;
    _load();
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _timer.cancel();
    _cancel.cancel();
    _text.dispose();
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    _visible = state == AppLifecycleState.resumed;
    if (_visible) _quietRefresh();
  }

  void _show(MessageThread t) {
    final known = {for (final m in _messages) m.id: m, for (final m in t.messages) m.id: m};
    setState(() {
      // Older pages that are already on the screen decide whether there is more.
      if (_thread == null) _hasOlder = t.hasOlder;
      _thread = t;
      _loadError = null;
      _messages = known.values.toList()..sort((a, b) => b.sentAt.compareTo(a.sentAt));
    });
  }

  Future<void> _load() async {
    try {
      final t = await _api.thread(widget.id);
      if (!mounted) return;
      _show(t);
      ref.read(unreadProvider.notifier).refresh();
    } on ApiError catch (e) {
      if (mounted) setState(() => _loadError = e);
    }
  }

  Future<void> _quietRefresh() async {
    if (_thread == null || !_visible || _refreshing) return;
    _refreshing = true;
    try {
      final t = await _api.thread(widget.id);
      if (mounted) _show(t);
    } on ApiError catch (_) {
    } finally {
      _refreshing = false;
    }
  }

  Future<void> _older() async {
    setState(() => _loadingOlder = true);
    try {
      final t = await _api.thread(widget.id, before: _messages.last.sentAtRaw);
      if (!mounted) return;
      setState(() {
        _hasOlder = t.hasOlder;
        _messages = [..._messages, for (final m in [...t.messages]..sort((a, b) => b.sentAt.compareTo(a.sentAt))) if (!_messages.any((x) => x.id == m.id)) m];
      });
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } finally {
      if (mounted) setState(() => _loadingOlder = false);
    }
  }

  Future<void> _attach() async {
    final picker = ref.read(workPickerProvider);
    final choose = await showModalBottomSheet<Future<List<PickedWork>> Function()>(context: context, useSafeArea: true, showDragHandle: true, builder: (c) => SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
      for (final (icon, label, pick) in [(Icons.photo_camera_outlined, 'Fotoğraf çek', picker.camera), (Icons.photo_library_outlined, 'Galeriden seç', picker.gallery), (Icons.attach_file_rounded, 'Dosya seç', picker.files)])
        ListTile(minTileHeight: 56, leading: Icon(icon, color: c.colors.brandText), title: Text(label), onTap: () => Navigator.pop(c, pick)),
      const SizedBox(height: 12),
    ])));
    if (choose == null || !mounted) return;
    String? problem;
    try {
      for (final work in await choose()) {
        if (_files.length >= maxMessageFiles) { problem = 'Bir mesaja en fazla $maxMessageFiles dosya ekleyebilirsin.'; break; }
        try {
          _files.add(_Draft(ReadyFile.from(work, _files.length + 1, prefix: 'foto')));
        } on ApiError catch (e) {
          problem = e.message;
        }
      }
    } on PlatformException catch (e) {
      problem = e.code.contains('denied') ? 'Kamera ya da fotoğraf izni kapalı. Telefonun ayarlarından maxkoç’a izin ver.' : 'Dosya alınamadı. Tekrar dene.';
    } catch (_) {
      problem = 'Dosya alınamadı. Tekrar dene.';
    }
    if (!mounted) return;
    setState(() => _error = problem);
    await _upload();
  }

  /// One file at a time: less memory, and the virus scan is not overloaded.
  Future<void> _upload() async {
    if (_uploading) return;
    _uploading = true;
    try {
      while (mounted) {
        final d = _files.where((f) => f.sent == null && f.error == null).firstOrNull;
        if (d == null) break;
        try {
          d.sent = await _api.upload(widget.id, d.file, (p) { if (mounted) setState(() => d.progress = p); }, _cancel);
        } on ApiError catch (e) {
          d.error = e.message;
        } catch (_) {
          d.error = 'Yüklenemedi. Tekrar dene.';
        }
        if (mounted) setState(() {});
      }
    } finally {
      _uploading = false;
    }
  }

  Future<void> _send() async {
    final body = _text.text.trim();
    if (_sending || (body.isEmpty && _files.isEmpty)) return;
    if (_files.any((f) => f.sent == null)) {
      setState(() => _error = _files.any((f) => f.error != null) ? 'Yüklenemeyen dosya var. Tekrar dene ya da kaldır.' : 'Dosya yükleniyor. Bitince gönderebilirsin.');
      return;
    }
    final ids = [for (final f in _files) f.sent!.id], known = {for (final m in _messages) m.id};
    setState(() { _sending = true; _error = null; });
    try {
      try {
        await _api.send(widget.id, body, ids);
      } on ApiError catch (e) {
        // The answer was lost: the message may have arrived, and sending it again would write it twice.
        if (e.status != null && e.status! < 500 || !await _arrived(known, body, ids)) rethrow;
      }
      if (!mounted) return;
      _text.clear();
      setState(_files.clear);
      await _load();
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _sending = false);
    }
  }

  Future<bool> _arrived(Set<String> known, String body, List<String> ids) async {
    try {
      final t = await _api.thread(widget.id);
      return t.messages.any((m) => m.mine && !known.contains(m.id) && m.body.trim() == body && m.files.map((f) => f.id).toSet().containsAll(ids));
    } on ApiError catch (_) {
      return false;
    }
  }

  Future<void> _open(MessageFile f) async {
    setState(() => _opening = f.id);
    try {
      final bytes = await _api.file(widget.id, f.id);
      if (!mounted) return;
      if (!await ref.read(fileOpenerProvider).open(f.name, f.contentType, bytes) && mounted) toast(context, 'Bu dosyayı açacak bir uygulama bulunamadı.');
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } catch (_) {
      if (mounted) toast(context, 'Dosya açılamadı. Tekrar dene.');
    } finally {
      if (mounted) setState(() => _opening = null);
    }
  }

  Future<bool> _leave() async => await showDialog<bool>(context: context, builder: (c) => AlertDialog(
      title: const Text('Mesaj gönderilmeden çıkılsın mı?'), content: const Text('Yazdığın mesaj ve eklediğin dosyalar kaybolur.'), actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
        TextButton(onPressed: () => Navigator.pop(c, true), child: const Text('Çık')),
      ])) ?? false;

  @override
  Widget build(BuildContext context) {
    ref.listen(messageArrivedProvider, (_, _) => _quietRefresh());
    return PopScope(
        canPop: _text.text.trim().isEmpty && _files.isEmpty,
        onPopInvokedWithResult: (popped, _) async {
          if (!popped && await _leave() && context.mounted) Navigator.of(context).pop();
        },
        child: SubPage(title: _thread?.conversation.name ?? 'Mesaj', child: _body(context)));
  }

  Widget _body(BuildContext context) {
    final t = _thread, c = context.colors;
    if (t == null) {
      final e = _loadError;
      if (e == null) return const Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor'));
      return StateMessage(icon: e.status == null ? Icons.wifi_off_rounded : Icons.error_outline_rounded, title: 'Yüklenemedi', text: e.message,
          action: 'Tekrar dene', onAction: () { setState(() => _loadError = null); _load(); });
    }
    final detail = conversationDetail(t.conversation.role, t.conversation.studentName, ref.read(sessionProvider).account?.role);
    final lastRead = _messages.where((m) => m.mine && m.read).firstOrNull?.id;
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Expanded(child: ListView(reverse: true, padding: const EdgeInsets.all(16), children: [
        for (final (i, m) in _messages.indexed) ...[
          _Bubble(m, read: m.id == lastRead, opening: _opening, onOpen: _opening == null ? _open : null),
          if (i == _messages.length - 1 || !_sameDay(m, _messages[i + 1]))
            Padding(padding: const EdgeInsets.symmetric(vertical: 10), child: Text(dayLabel(istanbul(m.sentAt)), textAlign: TextAlign.center, style: TextStyle(fontSize: 13, color: c.text2))),
        ],
        if (_messages.isEmpty) Padding(padding: const EdgeInsets.all(24), child: Text('Henüz mesaj yok. İlk mesajı sen yaz.', textAlign: TextAlign.center, style: TextStyle(color: c.text2))),
        if (_hasOlder) OutlinedButton(onPressed: _loadingOlder ? null : _older, child: Text(_loadingOlder ? 'Yükleniyor' : 'Daha eski mesajlar')),
        if (t.reviewedAt != null) Padding(padding: const EdgeInsets.all(8), child: Text('Kurum yönetimi bu yazışmayı ${istanbulDateTime(t.reviewedAt!)} tarihinde inceledi.', textAlign: TextAlign.center, style: TextStyle(fontSize: 13, color: c.text2))),
        if (detail.isNotEmpty) Text(detail, textAlign: TextAlign.center, style: TextStyle(fontSize: 13, color: c.text2)),
      ])),
      if (t.conversation.canSend) _composer(context) else Container(color: c.surface, padding: const EdgeInsets.all(16), child: Text('Bu yazışma kapandı, yeni mesaj gönderilemez.', textAlign: TextAlign.center, style: TextStyle(color: c.text2))),
    ]);
  }

  static bool _sameDay(Message a, Message b) {
    final x = istanbul(a.sentAt), y = istanbul(b.sentAt);
    return x.year == y.year && x.month == y.month && x.day == y.day;
  }

  Widget _composer(BuildContext context) {
    final c = context.colors;
    return Material(color: c.surface, child: Padding(padding: const EdgeInsets.fromLTRB(8, 8, 8, 8), child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      if (_files.isNotEmpty || _error != null)
        ConstrainedBox(constraints: BoxConstraints(maxHeight: MediaQuery.sizeOf(context).height * .25), child: SingleChildScrollView(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (_error != null) Padding(padding: const EdgeInsets.all(8), child: ErrorNote(_error!)),
          for (final f in _files) _draftRow(f),
        ]))),
      Row(crossAxisAlignment: CrossAxisAlignment.end, children: [
        IconButton(onPressed: _sending ? null : _attach, tooltip: 'Dosya ekle', constraints: const BoxConstraints(minWidth: 48, minHeight: 48), icon: const Icon(Icons.attach_file_rounded)),
        Expanded(child: TextField(controller: _text, enabled: !_sending, minLines: 1, maxLines: 4, maxLength: maxMessageLength, textCapitalization: TextCapitalization.sentences,
            onChanged: (_) => setState(() {}), buildCounter: (_, {required currentLength, required isFocused, maxLength}) => null, decoration: const InputDecoration(labelText: 'Mesajın'))),
        _sending
            ? const SizedBox.square(dimension: 48, child: Padding(padding: EdgeInsets.all(14), child: CircularProgressIndicator(strokeWidth: 2, semanticsLabel: 'Gönderiliyor')))
            : IconButton(onPressed: _text.text.trim().isEmpty && _files.isEmpty ? null : _send, tooltip: 'Gönder', color: c.brandText, constraints: const BoxConstraints(minWidth: 48, minHeight: 48), icon: const Icon(Icons.send_rounded)),
      ]),
    ])));
  }

  Widget _draftRow(_Draft f) {
    final c = context.colors;
    final state = f.error ?? (f.sent != null ? 'Eklendi' : f.progress >= 1 ? 'Kontrol ediliyor' : 'Yükleniyor, %${(f.progress * 100).floor()}');
    return Padding(padding: const EdgeInsets.only(left: 12), child: Row(children: [
      Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(f.file.name, style: const TextStyle(fontWeight: FontWeight.w600)),
        Text(state, style: TextStyle(fontSize: 13, color: f.error == null ? c.text2 : c.danger)),
      ])),
      if (f.error != null) IconButton(onPressed: () { setState(() { f.error = null; f.progress = 0; }); _upload(); }, tooltip: 'Tekrar dene: ${f.file.name}', constraints: const BoxConstraints(minWidth: 48, minHeight: 48), icon: const Icon(Icons.refresh_rounded)),
      // While it is on its way it cannot be taken back; an unsent file is removed by the server after a day.
      if (f.error != null || f.sent != null) IconButton(onPressed: _sending ? null : () => setState(() { _files.remove(f); _error = null; }), tooltip: 'Kaldır: ${f.file.name}', constraints: const BoxConstraints(minWidth: 48, minHeight: 48), icon: const Icon(Icons.close_rounded)),
    ]));
  }
}

class _Bubble extends StatelessWidget {
  const _Bubble(this.m, {required this.read, required this.opening, required this.onOpen});
  final Message m;
  final bool read;
  final String? opening;
  final void Function(MessageFile)? onOpen;
  @override
  Widget build(BuildContext context) {
    final c = context.colors, at = istanbul(m.sentAt);
    return Align(alignment: m.mine ? Alignment.centerRight : Alignment.centerLeft, child: FractionallySizedBox(widthFactor: .88, alignment: m.mine ? Alignment.centerRight : Alignment.centerLeft,
        child: Align(alignment: m.mine ? Alignment.centerRight : Alignment.centerLeft, child: Container(
            margin: const EdgeInsets.symmetric(vertical: 4), padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
            decoration: BoxDecoration(color: m.mine ? c.brandSoft : c.surface, borderRadius: BorderRadius.circular(radiusCard), border: Border.all(color: c.border)),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisSize: MainAxisSize.min, children: [
              Text(m.mine ? 'Sen' : m.sender, style: TextStyle(fontSize: 13, fontWeight: FontWeight.w600, color: c.brandText)),
              if (m.body.isNotEmpty) SelectableText(m.body),
              for (final f in m.files)
                TextButton.icon(onPressed: onOpen == null ? null : () => onOpen!(f), style: TextButton.styleFrom(padding: const EdgeInsets.symmetric(horizontal: 4), alignment: Alignment.centerLeft, foregroundColor: c.brandText),
                    icon: opening == f.id ? const SizedBox.square(dimension: 18, child: CircularProgressIndicator(strokeWidth: 2, semanticsLabel: 'Açılıyor'))
                        : Icon(f.contentType.startsWith('image/') ? Icons.image_outlined : Icons.description_outlined, size: 20),
                    label: Text('${f.name}, ${_size(f.size)}')),
              Text('${clock(at.hour * 60 + at.minute)}${read ? ', okundu' : ''}', style: TextStyle(fontSize: 13, color: c.text2)),
            ])))));
  }

  static String _size(int bytes) => bytes < 1024 * 1024 ? '${(bytes / 1024).ceil()} KB' : '${decimal((bytes / 1024 / 1024 * 10).round() / 10)} MB';
}
