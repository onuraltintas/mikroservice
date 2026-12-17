import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/cache.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

class _Meeting {
  _Meeting(Json j)
      : id = '${j['id']}',
        start = asTime(j['startTime']) ?? DateTime.now().toUtc(),
        minutes = asInt(j['durationMinutes']) ?? 0,
        title = asText(j['subject']) ?? 'Koçluk seansı',
        status = '${j['status'] ?? ''}',
        link = Uri.tryParse(asText(j['meetingLink']) ?? ''),
        note = asText(j['studentNote']),
        shared = asText(j['sharedNotes']),
        attendance = switch (j['attendanceStatus']) { 'Present' => 'Katıldın', 'Absent' => 'Katılmadın', 'Late' => 'Geç geldin', 'Excused' => 'Mazeretlisin', _ => null },
        _end = asTime(j['endTime']);
  final String id, title, status;
  final DateTime start;
  final int minutes;
  final Uri? link;
  final String? note, shared, attendance;
  final DateTime? _end;

  bool get cancelled => status == 'Cancelled';
  bool get over => status == 'Completed' || (_end ?? start.add(Duration(minutes: minutes))).isBefore(DateTime.now().toUtc());
  bool get canJoin => !cancelled && !over && link != null && link!.scheme == 'https' && link!.host.isNotEmpty;
  String get statusLabel => cancelled ? 'İptal edildi' : attendance ?? (status == 'Completed' ? 'Tamamlandı' : over ? 'Süresi geçti' : 'Planlandı');
}

class _Meetings {
  const _Meetings(this.items, this.totalPages);
  final List<_Meeting> items;
  final int totalPages;
  factory _Meetings.fromJson(dynamic raw) {
    final j = dataOf(raw);
    return _Meetings([for (final x in asMaps(j['items'])) _Meeting(x)], asInt(j['totalPages']) ?? 1);
  }
}

class SessionsScreen extends ConsumerStatefulWidget {
  const SessionsScreen({super.key});
  @override
  ConsumerState<SessionsScreen> createState() => _SessionsScreenState();
}

class _SessionsScreenState extends ConsumerState<SessionsScreen> {
  final _loader = GlobalKey<LoaderState<Loaded<_Meetings>>>();
  final _older = <_Meeting>[];
  int _page = 1;
  bool _busy = false;

  String get _me => ref.read(sessionProvider).account?.id ?? '';
  Future<dynamic> _fetch(int page) => ref.read(apiProvider).get('/api/sessions/student/$_me', query: {'pageNumber': page, 'pageSize': 25});

  Future<Loaded<_Meetings>> _load() async {
    final first = await loadCached<_Meetings>(ref.read(cacheProvider), _me, 'seanslar', () => _fetch(1), _Meetings.fromJson);
    _older.clear();
    _page = 1;
    return first;
  }

  Future<void> _more() async {
    setState(() => _busy = true);
    try {
      final next = _Meetings.fromJson(await _fetch(_page + 1));
      if (mounted) setState(() { _page++; _older.addAll(next.items); });
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _editNote(_Meeting m) async {
    final saved = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true, builder: (_) => _NoteSheet(m, _me));
    if (saved == true && mounted) await _loader.currentState?.reload();
  }

  @override
  Widget build(BuildContext context) => SubPage(title: 'Seanslar', child: Loader<Loaded<_Meetings>>(key: _loader, load: _load, isEmpty: (d) => d.data.items.isEmpty,
      empty: const StateMessage(icon: Icons.event_outlined, title: 'Henüz seansın yok', text: 'Öğretmenin seans planladığında burada görünür.'),
      builder: (context, loaded) {
        final all = [...loaded.data.items, ..._older];
        final next = all.where((m) => !m.over && !m.cancelled).toList()..sort((a, b) => a.start.compareTo(b.start));
        final past = all.where((m) => m.over || m.cancelled).toList()..sort((a, b) => b.start.compareTo(a.start));
        final more = !loaded.fromCache && _page < loaded.data.totalPages;
        Widget heading(String text) => Padding(padding: const EdgeInsets.only(top: 8), child: Semantics(header: true, child: Text(text, style: Theme.of(context).textTheme.titleLarge)));
        Widget card(_Meeting m) => _MeetingCard(m, onNote: loaded.fromCache ? null : () => _editNote(m));
        final rows = <Widget Function()>[
          if (loaded.savedAt != null) () => OfflineNote(loaded.savedAt!),
          () => heading('Yaklaşan'),
          if (next.isEmpty) () => Panel(child: Text('Planlanmış seans yok.', style: TextStyle(color: context.colors.text2))),
          for (final m in next) () => card(m),
          if (past.isNotEmpty) () => heading('Geçmiş'),
          for (final m in past) () => card(m),
          if (more) () => OutlinedButton(onPressed: _busy ? null : _more, child: Text(_busy ? 'Yükleniyor' : 'Daha fazla yükle')),
        ];
        return ListView.separated(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), itemCount: rows.length,
            separatorBuilder: (_, _) => const SizedBox(height: 10), itemBuilder: (_, i) => rows[i]());
      }));
}

class _MeetingCard extends StatelessWidget {
  const _MeetingCard(this.m, {required this.onNote});
  final _Meeting m;
  final VoidCallback? onNote;
  @override
  Widget build(BuildContext context) {
    final c = context.colors, at = istanbul(m.start);
    return Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Text(m.title, style: Theme.of(context).textTheme.titleMedium),
      Text('${dayLabel(at)}, ${clock(at.hour * 60 + at.minute)}${m.minutes > 0 ? ', ${m.minutes} dk' : ''}', style: TextStyle(color: c.text2)),
      const SizedBox(height: 4),
      Text(m.statusLabel, style: TextStyle(fontWeight: FontWeight.w600, color: m.cancelled ? c.danger : c.brandText)),
      if (m.canJoin) ...[
        const SizedBox(height: 10),
        FilledButton.icon(onPressed: () => launchUrl(m.link!, mode: LaunchMode.externalApplication), icon: const Icon(Icons.videocam_outlined), label: const Text('Görüşmeye katıl')),
      ],
      if (m.shared != null) ...[const SizedBox(height: 10), Text('Öğretmeninin notu', style: TextStyle(color: c.text2, fontWeight: FontWeight.w600)), Text(m.shared!)],
      if (!m.cancelled) ...[
        if (m.note != null) ...[const SizedBox(height: 10), Text('Notun', style: TextStyle(color: c.text2, fontWeight: FontWeight.w600)), Text(m.note!)],
        Align(alignment: Alignment.centerLeft, child: TextButton(onPressed: onNote, child: Text(m.note == null ? 'Not ekle' : 'Notu düzenle'))),
      ],
    ]));
  }
}

class _NoteSheet extends ConsumerStatefulWidget {
  const _NoteSheet(this.m, this.me);
  final _Meeting m;
  final String me;
  @override
  ConsumerState<_NoteSheet> createState() => _NoteSheetState();
}

class _NoteSheetState extends ConsumerState<_NoteSheet> {
  late final _text = TextEditingController(text: widget.m.note ?? '');
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    setState(() { _busy = true; _error = null; });
    final note = _text.text.trim();
    try {
      await ref.read(apiProvider).put('/api/sessions/${widget.m.id}/student-note', {'sessionId': widget.m.id, 'studentId': widget.me, 'note': note.isEmpty ? null : note});
      if (mounted) Navigator.pop(context, true);
    } on ApiError catch (e) {
      if (mounted) setState(() { _busy = false; _error = e.message; });
    }
  }

  @override
  Widget build(BuildContext context) => SingleChildScrollView(padding: EdgeInsets.fromLTRB(16, 0, 16, 16 + MediaQuery.viewInsetsOf(context).bottom),
      child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Semantics(header: true, child: Text('Seans notun', style: Theme.of(context).textTheme.titleLarge)),
        const SizedBox(height: 4),
        Text('Bu notu öğretmenin de görür.', style: TextStyle(color: context.colors.text2)),
        const SizedBox(height: 12),
        TextField(controller: _text, enabled: !_busy, minLines: 3, maxLines: 8, maxLength: 2000, decoration: const InputDecoration(labelText: 'Notun', alignLabelWithHint: true)),
        if (_error != null) ...[ErrorNote(_error!), const SizedBox(height: 12)],
        BusyButton(label: 'Kaydet', busy: _busy, onPressed: _save),
      ]));
}
