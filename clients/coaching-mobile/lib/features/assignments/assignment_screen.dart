import 'package:dio/dio.dart' show CancelToken;
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/files.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import '../plan/plan_api.dart';
import 'assignment_api.dart';
import 'assignments_screen.dart';

/// A file on its way to the server; it leaves the list once the server has accepted it.
class _Upload {
  _Upload(this.file);
  final ReadyFile file;
  String? attachmentId, error;
  /// The file may have arrived although the answer was lost; sending it again would then be refused.
  bool check = false;
  double progress = 0;
}

class AssignmentScreen extends ConsumerStatefulWidget {
  const AssignmentScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<AssignmentScreen> createState() => _AssignmentScreenState();
}

class _AssignmentScreenState extends ConsumerState<AssignmentScreen> {
  final _note = TextEditingController();
  final _uploads = <_Upload>[];
  final _cancel = CancelToken();
  Loaded<AssignmentDetail>? _data;
  ApiError? _loadError;
  String? _error, _opening;
  bool _editing = false, _busy = false, _sending = false, _added = false, _askedLost = false;

  late final String _me = ref.read(sessionProvider).account?.id ?? '';
  late final AssignmentApi _api = AssignmentApi(ref.read(apiProvider), _me);

  AssignmentDetail get _d => _data!.data;
  bool get _offline => _data?.fromCache ?? false;
  bool get _formOpen => _data != null && _d.canWork && (!_d.submitted || _editing);
  bool get _unsent => _uploads.isNotEmpty || (_formOpen && (_added || _note.text.trim() != (_d.note ?? '')));

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _cancel.cancel();
    _note.dispose();
    super.dispose();
  }

  /// [keepNote] leaves what the student is typing alone.
  Future<void> _load({bool keepNote = false}) async {
    try {
      final data = await loadCached<AssignmentDetail>(ref.read(cacheProvider), _me, 'odev-${widget.id}', () => _api.detail(widget.id),
          (raw) => AssignmentDetail.fromJson(raw, _me));
      if (!mounted) return;
      setState(() {
        _data = data;
        _loadError = null;
        if (!keepNote) _note.text = data.data.note ?? '';
      });
      if (!_askedLost && !data.fromCache && data.data.canWork) { _askedLost = true; _recoverPhoto(); }
    } on ApiError catch (e) {
      if (!mounted) return;
      if (_data == null) { setState(() => _loadError = e); } else { toast(context, assignmentMessage(e)); }
    }
  }

  Future<void> _recoverPhoto() async {
    try {
      final lost = await ref.read(workPickerProvider).lost();
      if (lost.isEmpty || !mounted) return;
      if (await _ask('Çektiğin fotoğraf duruyor', 'Son çektiğin fotoğraf yarım kalmıştı. Bu ödeve eklensin mi?', 'Ekle') && mounted) {
        setState(() => _editing = true);
        _add(lost);
      }
    } catch (_) {}
  }

  Future<bool> _ask(String title, String text, String yes) async => await showDialog<bool>(context: context, builder: (c) => AlertDialog(
      title: Text(title), content: Text(text), actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
        TextButton(onPressed: () => Navigator.pop(c, true), child: Text(yes)),
      ])) ?? false;

  Future<void> _pick(Future<List<PickedWork>> Function() choose) async {
    setState(() => _error = null);
    try {
      final chosen = await choose();
      if (mounted) _add(chosen);
    } on PlatformException catch (e) {
      if (mounted) {
        setState(() => _error = e.code.contains('denied') ? 'Kamera ya da fotoğraf izni kapalı. Telefonun ayarlarından maxkoç’a izin ver.' : 'Dosya alınamadı. Tekrar dene.');
      }
    } catch (_) {
      if (mounted) setState(() => _error = 'Dosya alınamadı. Tekrar dene.');
    }
  }

  void _add(List<PickedWork> chosen) {
    String? problem;
    for (final work in chosen) {
      final live = _d.files.where((f) => f.live);
      final count = live.length + _uploads.length;
      try {
        final file = ReadyFile.from(work, count + 1);
        final limit = limitProblem(count: count, bytes: file.bytes.length,
            totalBytes: live.fold<int>(0, (s, f) => s + f.size) + _uploads.fold<int>(0, (s, u) => s + u.file.bytes.length));
        if (limit != null) { problem = limit; break; }
        _uploads.add(_Upload(file));
      } on ApiError catch (e) {
        problem = e.message;
      }
    }
    setState(() => _error = problem);
    _sendNext();
  }

  /// One file at a time: less memory, and the virus scan is not overloaded.
  Future<void> _sendNext() async {
    if (_sending) return;
    _sending = true;
    try {
      while (mounted) {
        final next = _uploads.where((u) => u.error == null).firstOrNull;
        if (next == null) break;
        await _send(next);
      }
    } finally {
      _sending = false;
    }
  }

  Future<void> _send(_Upload u) async {
    try {
      for (var attempt = 0; ; attempt++) {
        try {
          if (u.check && u.attachmentId != null) {
            u.check = false;
            final known = AssignmentDetail.fromJson(await _api.detail(widget.id), _me).files.where((f) => f.id == u.attachmentId).firstOrNull;
            if (known?.status == 'Clean') break;
            if (known?.status == 'Rejected') throw const ApiError('', status: 400, code: 'Attachment.Rejected');
          }
          u.attachmentId ??= await _api.reserve(widget.id, u.file);
          if (!mounted || !_uploads.contains(u)) return;
          await _api.send(widget.id, u.attachmentId!, u.file, (p) { if (mounted && _uploads.contains(u)) setState(() => u.progress = p); }, _cancel);
          break;
        } on ApiError catch (e) {
          if (e.code != 'Attachment.UploadExpired' || attempt > 0) rethrow;
          u.attachmentId = null;
        }
      }
      if (!mounted) return;
      _accepted(u);
    } on ApiError catch (e) {
      if (!mounted) return;
      setState(() => u.error = assignmentMessage(e));
    } catch (_) {
      if (mounted) setState(() => u.error = 'Yüklenemedi. Tekrar dene.');
    }
  }

  void _accepted(_Upload u) {
    setState(() {
      _added = true;
      _uploads.remove(u);
      if (_d.files.every((f) => f.id != u.attachmentId)) {
        _d.files.add(WorkFile(id: u.attachmentId!, name: u.file.name, contentType: u.file.contentType, size: u.file.bytes.length, status: 'Clean'));
      }
    });
  }

  Future<void> _retry(_Upload u) async {
    setState(() { u.error = null; u.progress = 0; u.check = true; });
    await _sendNext();
  }

  Future<void> _drop(_Upload u) async {
    setState(() => _uploads.remove(u));
    if (u.attachmentId != null) {
      try { await _api.remove(widget.id, u.attachmentId!); } catch (_) {}
    }
  }

  Future<void> _remove(WorkFile f) async {
    if (!await _ask('Dosya kaldırılsın mı?', '“${f.name}” ödevinden silinir.', 'Kaldır') || !mounted) return;
    setState(() { _busy = true; _error = null; });
    try {
      await _api.remove(widget.id, f.id);
      if (mounted) setState(() { _d.files.removeWhere((x) => x.id == f.id); _added = true; });
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = assignmentMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _open(WorkFile f, Future<Uint8List> Function() download) async {
    setState(() => _opening = f.id);
    try {
      final bytes = await download();
      if (!mounted) return;
      final opened = await ref.read(fileOpenerProvider).open(f.name, f.contentType, bytes);
      if (!opened && mounted) toast(context, 'Bu dosyayı açacak bir uygulama bulunamadı.');
    } on ApiError catch (e) {
      if (mounted) toast(context, assignmentMessage(e));
    } catch (_) {
      if (mounted) toast(context, 'Dosya açılamadı. Tekrar dene.');
    } finally {
      if (mounted) setState(() => _opening = null);
    }
  }

  Future<void> _submit() async {
    if (_busy) return;
    if (_uploads.isNotEmpty) {
      setState(() => _error = _uploads.any((u) => u.error != null)
          ? 'Yüklenemeyen dosya var. Tekrar dene ya da kaldır, sonra teslim et.' : 'Dosyalar yükleniyor. Bitince teslim edebilirsin.');
      return;
    }
    final note = _note.text.trim();
    if (note.isEmpty && !_d.files.any((f) => f.live) &&
        !await _ask('Boş teslim edilsin mi?', 'Dosya ya da not eklemedin. Yine de teslim edilsin mi?', 'Teslim et')) {
      return;
    }
    if (!mounted) return;
    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; });
    try {
      await _api.submit(widget.id, note.isEmpty ? null : note);
      if (!mounted) return;
      setState(() { _editing = false; _added = false; });
      ref.read(studyRevisionProvider.notifier).state++;
      await _load();
      if (mounted) toast(context, 'Ödevin teslim edildi.');
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = assignmentMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => PopScope(
      canPop: !_unsent,
      onPopInvokedWithResult: (popped, _) async {
        if (popped) return;
        final leave = await _ask('Teslim etmeden çıkılsın mı?', 'Yazdığın not ve yüklenmeyen dosyalar kaybolur. Yüklenen dosyalar ödevde kalır.', 'Çık');
        if (leave && context.mounted) Navigator.of(context).pop();
      },
      child: Scaffold(appBar: AppBar(title: const Text('Ödev')),
          body: SafeArea(child: Center(child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 720), child: _body(context))))));

  Widget _body(BuildContext context) {
    if (_data == null) {
      final e = _loadError;
      if (e == null) return const Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor'));
      return StateMessage(icon: e.status == null ? Icons.wifi_off_rounded : Icons.error_outline_rounded, title: 'Yüklenemedi', text: assignmentMessage(e),
          action: 'Tekrar dene', onAction: () { setState(() => _loadError = null); _load(); });
    }
    final d = _d, c = context.colors, text = Theme.of(context).textTheme;
    final (state, label) = d.state;
    Widget line(IconData icon, String value) => Padding(padding: const EdgeInsets.only(top: 6), child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Padding(padding: const EdgeInsets.only(top: 2), child: Icon(icon, size: 18, color: c.text2)), const SizedBox(width: 8),
          Expanded(child: Text(value, style: TextStyle(color: c.text2)))]));
    return RefreshIndicator(onRefresh: () => _load(keepNote: _unsent), child: ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
      if (_data!.savedAt != null) ...[OfflineNote(_data!.savedAt!), const SizedBox(height: 12)],
      Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Wrap(spacing: 8, runSpacing: 6, crossAxisAlignment: WrapCrossAlignment.center, children: [
          if (d.subject != null) Text(d.subject!, style: TextStyle(color: c.brandText, fontWeight: FontWeight.w600)),
          WorkBadge(state, label),
        ]),
        const SizedBox(height: 8),
        Semantics(header: true, child: Text(d.title, style: text.titleLarge)),
        line(Icons.event_rounded, 'Son teslim: ${istanbulDateTime(d.dueDate)}'),
        if (d.minutes != null) line(Icons.timer_outlined, 'Yaklaşık ${d.minutes} dk'),
        if (d.book != null) line(Icons.menu_book_outlined, d.book!),
        if (d.description != null) ...[const SizedBox(height: 12), SelectableText(d.description!, style: text.bodyLarge)],
      ])),
      if (d.instructions.isNotEmpty) ...[
        const SizedBox(height: 16),
        _section('Öğretmeninin dosyaları', [for (final f in d.instructions) _fileRow(f, () => _api.teacherContent(d.id, f.id))]),
      ],
      if (d.ownStatus == 'Graded') ...[
        const SizedBox(height: 16),
        Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('Değerlendirme', style: text.titleMedium),
          if (d.score != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text(d.maxScore == null ? '${decimal(d.score!)} puan' : '${decimal(d.score!)}/${decimal(d.maxScore!)}', style: text.headlineSmall)),
          const SizedBox(height: 6),
          Text(d.feedback ?? 'Öğretmenin yorum yazmadı.', style: TextStyle(color: d.feedback == null ? c.text2 : c.text)),
        ])),
      ],
      const SizedBox(height: 16),
      if (_formOpen) _form(context) else _submission(context),
    ]));
  }

  Widget _section(String title, List<Widget> children) => Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text(title, style: Theme.of(context).textTheme.titleMedium), const SizedBox(height: 4), ...children]));

  static String _size(int bytes) => bytes < 1024 * 1024 ? '${(bytes / 1024).ceil()} KB' : '${decimal((bytes / 1024 / 1024 * 10).round() / 10)} MB';

  Widget _fileRow(WorkFile f, Future<Uint8List> Function() download, {VoidCallback? onRemove}) {
    final c = context.colors;
    final status = switch (f.status) { 'Clean' => _size(f.size), 'Rejected' => 'Güvenlik kontrolünden geçmedi', _ => 'Kontrol ediliyor' };
    final canOpen = f.clean && !_offline && _opening == null;
    return ConstrainedBox(constraints: const BoxConstraints(minHeight: 52), child: Row(children: [
      Expanded(child: InkWell(onTap: canOpen ? () => _open(f, download) : null, borderRadius: BorderRadius.circular(radiusControl),
          child: Semantics(button: canOpen, child: Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: Row(children: [
            _opening == f.id ? const SizedBox.square(dimension: 22, child: CircularProgressIndicator(strokeWidth: 2, semanticsLabel: 'Açılıyor'))
                : Icon(f.contentType.startsWith('image/') ? Icons.image_outlined : Icons.description_outlined, size: 22, color: c.brandText),
            const SizedBox(width: 10),
            Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(f.name, style: const TextStyle(fontWeight: FontWeight.w600)),
              Text(status, style: TextStyle(fontSize: 13, color: f.status == 'Rejected' ? c.danger : c.text2)),
            ])),
          ]))))),
      if (onRemove != null) IconButton(onPressed: onRemove, tooltip: 'Kaldır: ${f.name}', constraints: const BoxConstraints(minWidth: 48, minHeight: 48), icon: const Icon(Icons.close_rounded)),
    ]));
  }

  Widget _uploadRow(_Upload u) {
    final c = context.colors;
    return Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Text(u.file.name, style: const TextStyle(fontWeight: FontWeight.w600)),
      const SizedBox(height: 4),
      if (u.error == null) ...[
        Text(u.progress >= 1 ? 'Dosya kontrol ediliyor' : 'Yükleniyor, %${(u.progress * 100).floor()}', style: TextStyle(fontSize: 13, color: c.text2)),
        const SizedBox(height: 6),
        LinearProgressIndicator(value: u.progress > 0 && u.progress < 1 ? u.progress : null, color: c.brand, backgroundColor: c.muted, semanticsLabel: u.file.name),
      ] else ...[
        Text(u.error!, style: TextStyle(fontSize: 14, color: c.danger)),
        Wrap(spacing: 8, children: [
          TextButton(onPressed: () => _retry(u), child: const Text('Tekrar dene')),
          TextButton(onPressed: () => _drop(u), child: const Text('Kaldır')),
        ]),
      ],
    ]));
  }

  Widget _submission(BuildContext context) {
    final d = _d, c = context.colors, text = Theme.of(context).textTheme;
    if (!d.submitted) {
      return Panel(child: Text(d.status == 'Cancelled' ? 'Bu ödev iptal edildi.' : 'Bu ödev teslime kapalı.', style: TextStyle(color: c.text2)));
    }
    return Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Text('Teslimin', style: text.titleMedium),
      if (d.submittedAt != null) Text(istanbulDateTime(d.submittedAt!), style: TextStyle(color: c.text2)),
      if (d.note != null) ...[const SizedBox(height: 8), Text(d.note!)],
      for (final f in d.files) _fileRow(f, () => _api.ownContent(d.id, f.id)),
      if (d.note == null && d.files.isEmpty) ...[const SizedBox(height: 8), Text('Dosya ya da not eklemeden teslim ettin.', style: TextStyle(color: c.text2))],
      if (d.canWork) ...[
        const SizedBox(height: 12),
        OutlinedButton(onPressed: _offline ? null : () => setState(() => _editing = true), child: const Text('Teslimi değiştir')),
      ],
    ]));
  }

  Widget _form(BuildContext context) {
    final d = _d, c = context.colors, text = Theme.of(context).textTheme;
    final off = _busy || _offline;
    final picker = ref.read(workPickerProvider);
    return Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Text(d.submitted ? 'Teslimi değiştir' : 'Teslim et', style: text.titleMedium),
      if (d.late) Padding(padding: const EdgeInsets.only(top: 6), child: Text('Son tarih geçti, yine de teslim edebilirsin.', style: TextStyle(color: c.danger))),
      if (_offline) Padding(padding: const EdgeInsets.only(top: 6), child: Text('Teslim etmek için internet gerekir.', style: TextStyle(color: c.text2))),
      const SizedBox(height: 12),
      OutlinedButton.icon(onPressed: off ? null : () => _pick(picker.camera), icon: const Icon(Icons.photo_camera_outlined), label: const Text('Fotoğraf çek')),
      const SizedBox(height: 8),
      OutlinedButton.icon(onPressed: off ? null : () => _pick(picker.gallery), icon: const Icon(Icons.photo_library_outlined), label: const Text('Galeriden seç')),
      const SizedBox(height: 8),
      OutlinedButton.icon(onPressed: off ? null : () => _pick(picker.files), icon: const Icon(Icons.attach_file_rounded), label: const Text('Dosya seç')),
      const SizedBox(height: 6),
      Text('En fazla 10 dosya, her biri 10 MB.', style: TextStyle(fontSize: 13, color: c.text2)),
      for (final f in d.files) _fileRow(f, () => _api.ownContent(d.id, f.id), onRemove: off ? null : () => _remove(f)),
      for (final u in _uploads) _uploadRow(u),
      const SizedBox(height: 12),
      TextField(controller: _note, enabled: !off, minLines: 3, maxLines: 8, maxLength: 1000, onChanged: (_) => setState(() {}),
          decoration: const InputDecoration(labelText: 'Öğretmenine not (isteğe bağlı)', alignLabelWithHint: true)),
      if (_error != null) ...[const SizedBox(height: 8), ErrorNote(_error!)],
      const SizedBox(height: 12),
      BusyButton(label: 'Ödevi teslim et', busy: _busy, onPressed: _offline ? null : _submit),
      if (d.submitted && _uploads.isEmpty)
        TextButton(onPressed: _busy ? null : () => setState(() { _editing = false; _error = null; _note.text = d.note ?? ''; }), child: const Text('Vazgeç')),
    ]));
  }
}
