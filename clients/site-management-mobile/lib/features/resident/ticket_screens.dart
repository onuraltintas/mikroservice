import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_picker/image_picker.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

/// Ticket statuses as the server numbers them.
const ticketStatus = {1: 'Açık', 2: 'İşlemde', 3: 'Çözüldü', 4: 'Kapandı'};

Accent ticketAccent(BuildContext context, int status) => switch (status) {
      1 => Accent(context.c.warning, context.c.warningSoft),
      2 => Accent.notice(context),
      3 => Accent.finance(context),
      _ => Accent(context.c.text3, context.c.surface2),
    };

/// 15.12.2026: one request with its photos and messages. The resident who opened it, management and staff write here;
/// management and staff also change its status.
class TicketDetailScreen extends ConsumerStatefulWidget {
  const TicketDetailScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<TicketDetailScreen> createState() => _TicketDetailState();
}

class _TicketDetailState extends ConsumerState<TicketDetailScreen> {
  final _text = TextEditingController();
  Json? _thread;
  Object? _error;
  bool _busy = false;

  @override
  void initState() { super.initState(); _load(); }

  Future<void> _load() async {
    final api = ref.read(apiProvider);
    try {
      final t = await api.get(api.p('/tickets/${widget.id}/thread')) as Json;
      if (mounted) setState(() { _thread = t; _error = null; });
    } catch (e) {
      if (mounted) setState(() => _error = e);
    }
  }

  Future<void> _send() async {
    final body = _text.text.trim();
    if (body.isEmpty) return;
    setState(() => _busy = true);
    final api = ref.read(apiProvider);
    try {
      await api.post(api.p('/tickets/${widget.id}/comments'), {'body': body});
      _text.clear();
      await _load();
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
    if (mounted) setState(() => _busy = false);
  }

  Future<void> _addPhoto(ImageSource source) async {
    final f = await ImagePicker().pickImage(source: source, imageQuality: 75, maxWidth: 2000);
    if (f == null) return;
    final api = ref.read(apiProvider);
    try {
      await api.upload(api.p('/tickets/${widget.id}/photos'), 'file', await f.readAsBytes(), f.name);
      await _load();
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  Future<void> _status(int status) async {
    final api = ref.read(apiProvider);
    final t = _thread!['ticket'] as Json;
    try {
      await api.patch(api.p('/tickets/${widget.id}/status'), {'status': status, 'managerNote': t['managerNote']});
      await _load();
      if (mounted) toast(context, 'Durum: ${ticketStatus[status]}');
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final th = _thread;
    if (th == null) {
      return Scaffold(appBar: AppBar(title: const Text('Talep')), body: _error == null
          ? const Center(child: CircularProgressIndicator())
          : EmptyView(icon: Icons.error_outline_rounded, title: 'Talep açılamadı', text: '$_error'));
    }
    final t = th['ticket'] as Json;
    final status = t['status'] as int;
    final photos = (th['photos'] as List).cast<String>();
    final comments = (th['comments'] as List).cast<Json>();
    final closed = status == 4;
    return Scaffold(
      appBar: AppBar(title: const Text('Talep'), actions: [
        if (th['canUpdateStatus'] == true) PopupMenuButton<int>(
          tooltip: 'Durumu değiştir', icon: const Icon(Icons.flag_rounded), onSelected: _status,
          itemBuilder: (_) => [for (final k in const [2, 3, 4]) CheckedPopupMenuItem(value: k, checked: status == k, child: Text(ticketStatus[k]!))]),
      ]),
      body: Column(children: [
        Expanded(child: RefreshIndicator(onRefresh: _load, child: ListView(padding: const EdgeInsets.all(16), children: [
          Card(child: Padding(padding: const EdgeInsets.all(16), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Row(children: [
              Expanded(child: Text(t['title'] as String, style: Theme.of(context).textTheme.titleLarge)),
              Pill(ticketStatus[status] ?? '', fg: ticketAccent(context, status).fg, bg: ticketAccent(context, status).bg),
            ]),
            const SizedBox(height: 4),
            Text([t['category'], if (th['unit'] != null) th['unit'], if ((th['openedBy'] as String).isNotEmpty) th['openedBy'], ago(t['createdAtUtc'] as String)].join(' · '),
                style: TextStyle(color: context.c.text3, fontSize: 13)),
            const SizedBox(height: 10),
            Text(t['description'] as String),
          ]))),
          if (photos.isNotEmpty || !closed) Section(title: 'Fotoğraflar', child: SizedBox(height: 96, child: ListView(scrollDirection: Axis.horizontal, children: [
            for (final p in photos) Padding(padding: const EdgeInsets.only(right: 8), child: _Photo(ticket: widget.id, photo: p)),
            if (!closed && photos.length < 4) _AddPhoto(onPick: _addPhoto),
          ]))),
          Section(title: 'Mesajlar', child: comments.isEmpty
              ? Card(child: EmptyView(icon: Icons.forum_rounded, title: 'Henüz mesaj yok', text: 'Soru ya da bilgi için aşağıdan yazın.', accent: Accent.ticket(context)))
              : Column(children: [for (final c in comments) _Bubble(c)])),
          if (t['managerNote'] != null) Card(color: context.c.brandTint, child: ListTile(
              leading: const Icon(Icons.sticky_note_2_rounded), title: const Text('Yönetimin notu'), subtitle: Text(t['managerNote'] as String))),
        ]))),
        if (!closed) SafeArea(top: false, child: Padding(padding: const EdgeInsets.fromLTRB(12, 6, 8, 8), child: Row(children: [
          Expanded(child: TextField(controller: _text, minLines: 1, maxLines: 4, maxLength: 2000, textCapitalization: TextCapitalization.sentences,
              decoration: const InputDecoration(hintText: 'Mesaj yazın', counterText: ''))),
          const SizedBox(width: 6),
          IconButton.filled(tooltip: 'Gönder', onPressed: _busy ? null : _send, icon: const Icon(Icons.send_rounded)),
        ]))),
      ]),
    );
  }
}

class _Bubble extends StatelessWidget {
  const _Bubble(this.c);
  final Json c;
  @override
  Widget build(BuildContext context) {
    final mine = c['mine'] == true;
    return Align(
      alignment: mine ? Alignment.centerRight : Alignment.centerLeft,
      child: Container(
        constraints: const BoxConstraints(maxWidth: 520),
        margin: const EdgeInsets.only(bottom: 8),
        padding: const EdgeInsets.fromLTRB(14, 10, 14, 10),
        decoration: BoxDecoration(
          color: mine ? context.c.brandTint : context.c.surface2,
          borderRadius: BorderRadius.circular(16),
        ),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('${c['authorName']}${c['fromManagement'] == true ? ' · Yönetim' : ''}',
              style: TextStyle(fontWeight: FontWeight.w700, fontSize: 13, color: context.c.text2)),
          const SizedBox(height: 2),
          Text(c['body'] as String),
          const SizedBox(height: 2),
          Text(ago(c['createdAtUtc'] as String), style: TextStyle(fontSize: 11, color: context.c.text3)),
        ]),
      ),
    );
  }
}

class _Photo extends ConsumerStatefulWidget {
  const _Photo({required this.ticket, required this.photo});
  final String ticket, photo;
  @override
  ConsumerState<_Photo> createState() => _PhotoState();
}

class _PhotoState extends ConsumerState<_Photo> {
  late final Future<Uint8List> _bytes = () {
    final api = ref.read(apiProvider);
    return api.bytes(api.p('/tickets/${widget.ticket}/photos/${widget.photo}'));
  }();

  @override
  Widget build(BuildContext context) => FutureBuilder<Uint8List>(
        future: _bytes,
        builder: (context, s) => Semantics(
          label: 'Talep fotoğrafı', button: true,
          child: InkWell(
            borderRadius: BorderRadius.circular(12),
            onTap: s.data == null ? null : () => showDialog(context: context, builder: (c) => Dialog(
                insetPadding: const EdgeInsets.all(12), child: InteractiveViewer(child: Image.memory(s.data!)))),
            child: ClipRRect(borderRadius: BorderRadius.circular(12), child: SizedBox(width: 96, height: 96,
                child: s.data == null ? ColoredBox(color: context.c.surface2, child: const Center(child: CircularProgressIndicator(strokeWidth: 2)))
                    : Image.memory(s.data!, fit: BoxFit.cover))),
          ),
        ),
      );
}

class _AddPhoto extends StatelessWidget {
  const _AddPhoto({required this.onPick});
  final void Function(ImageSource) onPick;
  @override
  Widget build(BuildContext context) => SizedBox(width: 96, height: 96, child: OutlinedButton(
        style: OutlinedButton.styleFrom(padding: EdgeInsets.zero, shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12))),
        onPressed: () => showModalBottomSheet(context: context, builder: (c) => SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
          ListTile(leading: const Icon(Icons.photo_camera_rounded), title: const Text('Fotoğraf çek'), onTap: () { Navigator.pop(c); onPick(ImageSource.camera); }),
          ListTile(leading: const Icon(Icons.photo_library_rounded), title: const Text('Galeriden seç'), onTap: () { Navigator.pop(c); onPick(ImageSource.gallery); }),
        ]))),
        child: const Column(mainAxisSize: MainAxisSize.min, children: [Icon(Icons.add_a_photo_rounded), SizedBox(height: 4), Text('Ekle', style: TextStyle(fontSize: 12))]),
      ));
}
