import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/files.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import 'message_api.dart';
import 'unread.dart';

/// One conversation: the messages, a reply box and, when the server allows, a file button.
class ThreadScreen extends ConsumerStatefulWidget {
  const ThreadScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<ThreadScreen> createState() => _ThreadScreenState();
}

class _ThreadScreenState extends ConsumerState<ThreadScreen> {
  final _reply = TextEditingController();
  final _scroll = ScrollController();
  Thread? _thread;
  ApiError? _error;
  bool _busy = false, _files = false;
  double? _progress;
  Timer? _poll;

  /// Kept while a send is unanswered, so trying again does not store it twice.
  String? _draftId;

  /// Stays with the side and institution the page was opened in, also under a page of another one.
  late final MessageApi _api;
  late final bool _readOnly;

  @override
  void initState() {
    super.initState();
    _api = ref.read(messageApiProvider);
    _readOnly = ref.read(viewProvider).workspace?.readOnly == true;
    _load();
    _api.filesEnabled().then((on) { if (mounted) setState(() => _files = on); });
    // New replies show up while the page is open, even without phone notices.
    _poll = Timer.periodic(const Duration(seconds: 30), (_) { if (!_busy) _load(quiet: true); });
  }

  @override
  void dispose() {
    _poll?.cancel();
    _reply.dispose();
    _scroll.dispose();
    super.dispose();
  }

  Future<void> _load({bool quiet = false}) async {
    try {
      final thread = await _api.thread(widget.id);
      if (!mounted) return;
      final grew = thread.messages.length != _thread?.messages.length;
      setState(() { _thread = thread; _error = null; });
      ref.read(unreadProvider.notifier).refresh();
      if (grew) _toEnd();
    } on ApiError catch (e) {
      if (!mounted) return;
      if (_thread == null || e.status == 403 || e.status == 404) {
        setState(() { _error = e; if (e.status == 403 || e.status == 404) _thread = null; });
      } else if (!quiet) {
        toast(context, e.message);
      }
    }
  }

  void _toEnd() => WidgetsBinding.instance.addPostFrameCallback((_) {
        if (_scroll.hasClients) _scroll.jumpTo(_scroll.position.maxScrollExtent);
      });

  Future<void> _send() async {
    final body = _reply.text.trim();
    if (body.isEmpty || _busy) return;
    _draftId ??= newId();
    setState(() => _busy = true);
    try {
      final thread = await _api.send(widget.id, id: _draftId!, body: body);
      _draftId = null;
      _reply.clear();
      if (mounted) setState(() => _thread = thread);
      _toEnd();
    } on ApiError catch (e) {
      if (mounted) toast(context, messageProblem(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _pick(Future<List<PickedWork>> Function(WorkPicker p) how) async {
    List<PickedWork> picked;
    try {
      picked = await how(ref.read(workPickerProvider));
    } on PlatformException {
      if (mounted) toast(context, 'Dosya seçilemedi. Uygulamaya izin verdiğinizden emin olun.');
      return;
    }
    if (picked.isEmpty || !mounted) return;
    final file = picked.first;
    final name = file.fromCamera ? 'foto-${DateTime.now().millisecondsSinceEpoch}.jpg' : file.name;
    if (fileCheck(name, file.bytes.length) case final problem?) return toast(context, problem);
    setState(() { _busy = true; _progress = 0; });
    try {
      final thread = await _api.sendFile(widget.id, id: newId(), name: name, bytes: file.bytes,
          onProgress: (p) { if (mounted) setState(() => _progress = p); });
      if (mounted) setState(() => _thread = thread);
      _toEnd();
    } on ApiError catch (e) {
      if (mounted) toast(context, messageProblem(e));
    } finally {
      if (mounted) setState(() { _busy = false; _progress = null; });
    }
  }

  void _attach() => showModalBottomSheet<void>(context: context, showDragHandle: true, builder: (sheet) => SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
        for (final (icon, label, how) in <(IconData, String, Future<List<PickedWork>> Function(WorkPicker))>[
          (Icons.photo_camera_outlined, 'Fotoğraf çek', (p) => p.camera()),
          (Icons.photo_library_outlined, 'Galeriden seç', (p) => p.gallery()),
          (Icons.description_outlined, 'PDF ya da resim dosyası', (p) => p.files()),
        ])
          ListTile(minTileHeight: 56, leading: Icon(icon), title: Text(label), onTap: () { Navigator.pop(sheet); _pick(how); }),
        Padding(padding: const EdgeInsets.fromLTRB(16, 4, 16, 16), child: Text('PDF, JPG veya PNG; en fazla 10 MB.', style: TextStyle(color: context.colors.text2))),
      ])));

  Future<void> _download(Message m) async {
    final f = m.file!;
    try {
      final bytes = await _api.file(widget.id, f.id);
      final opened = await ref.read(fileOpenerProvider).open(f.name, f.type, bytes);
      if (!opened && mounted) toast(context, 'Bu dosyayı açabilecek bir uygulama bulunamadı.');
    } on ApiError catch (e) {
      if (mounted) toast(context, messageProblem(e));
    } catch (_) {
      if (mounted) toast(context, 'Dosya açılamadı.');
    }
  }

  @override
  Widget build(BuildContext context) {
    ref.listen(messageArrivedProvider, (_, _) => _load(quiet: true));
    final thread = _thread;
    if (thread == null) {
      return SubPage(title: 'Mesaj', child: _error == null
          ? const Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor'))
          : StateMessage(icon: Icons.error_outline_rounded, title: 'Yazışma açılamadı', text: _error!.message, action: 'Tekrar deneyin',
              onAction: () { setState(() => _error = null); _load(); }));
    }
    final c = context.colors;
    final conversation = thread.conversation;
    return SubPage(title: conversation.counterpart, child: Column(children: [
      Expanded(child: RefreshIndicator(onRefresh: _load, child: ListView(controller: _scroll, physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.all(16), children: [
            Text('${conversation.studentName} hakkında', style: TextStyle(color: c.text2)),
            for (final r in thread.reviews)
              Text('${r.viewer} bu yazışmayı${r.at == null ? '' : ' ${istanbulDateTime(r.at!)} tarihinde'} inceledi.', style: TextStyle(fontSize: 13, color: c.text2)),
            const SizedBox(height: 12),
            for (final m in thread.messages) _bubble(m),
            if (thread.receipt case final receipt?) Align(alignment: Alignment.centerRight,
                child: Text(receipt, style: TextStyle(fontSize: 13, color: c.text2))),
          ]))),
      if (_progress != null) LinearProgressIndicator(value: _progress! >= 1 ? null : _progress, semanticsLabel: _progress! >= 1 ? 'Dosya kontrol ediliyor' : 'Dosya gönderiliyor'),
      if (thread.canWrite && !_readOnly) _composer() else Padding(padding: const EdgeInsets.all(16),
          child: Text(_readOnly ? 'Kurum salt okunur olduğu için yanıt yazılamıyor.' : 'Bu yazışmaya artık yanıt yazılamıyor.', style: TextStyle(color: c.text2))),
    ]));
  }

  Widget _bubble(Message m) {
    final c = context.colors;
    return Align(alignment: m.ours ? Alignment.centerRight : Alignment.centerLeft, child: ConstrainedBox(
        constraints: BoxConstraints(maxWidth: MediaQuery.sizeOf(context).width * .8),
        child: Container(margin: const EdgeInsets.only(bottom: 10), padding: const EdgeInsets.all(12),
            decoration: BoxDecoration(color: m.ours ? c.brandSoft : c.surface, borderRadius: BorderRadius.circular(radiusCard),
                border: Border.all(color: c.border)),
            child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text([m.mine ? 'Siz' : m.senderName, if (m.sentAt != null) istanbulDateTime(m.sentAt!)].join(' · '),
                  style: TextStyle(fontSize: 13, color: c.text2)),
              if (m.body.isNotEmpty) SelectableText(m.body),
              if (m.file != null) TextButton.icon(onPressed: () => _download(m), icon: const Icon(Icons.attach_file_rounded),
                  label: Text(fileLabel(m.file!.name, m.file!.size), overflow: TextOverflow.ellipsis)),
            ]))));
  }

  Widget _composer() => Container(padding: const EdgeInsets.fromLTRB(8, 8, 8, 8),
      decoration: BoxDecoration(color: context.colors.surface, border: Border(top: BorderSide(color: context.colors.border))),
      child: Row(crossAxisAlignment: CrossAxisAlignment.end, children: [
        if (_files) IconButton(onPressed: _busy ? null : _attach, icon: const Icon(Icons.attach_file_rounded), tooltip: 'Dosya gönder'),
        Expanded(child: TextField(controller: _reply, minLines: 1, maxLines: 5, maxLength: maxMessageLength, textCapitalization: TextCapitalization.sentences,
            onChanged: (_) => _draftId = null,
            decoration: const InputDecoration(hintText: 'Yanıtınızı yazın', counterText: ''))),
        const SizedBox(width: 4),
        IconButton.filled(onPressed: _busy ? null : _send, icon: const Icon(Icons.send_rounded), tooltip: 'Gönder'),
      ]));
}
