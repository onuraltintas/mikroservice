import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';
import 'meeting_logic.dart';

/// 19.12.2026: general assemblies on the phone. Creating a meeting and editing its agenda stay on the web; here the manager
/// shares the documents, marks attendance and enters votes, and residents read the call and the minutes.
class MeetingsScreen extends ConsumerWidget {
  const MeetingsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Genel kurul')),
      body: CachedLoader<List>(
        cacheKey: 'meetings-${api.propertyId}',
        load: () async => await api.get(api.p('/general-meetings')) as List,
        builder: (context, list, reload) {
          final rows = list.cast<Json>();
          return RefreshIndicator(onRefresh: reload, child: ListView(padding: const EdgeInsets.all(16), children: [
            if (rows.isEmpty)
              EmptyView(icon: Icons.account_balance_rounded, title: 'Henüz genel kurul yok',
                  text: 'Toplantıyı web panelinden oluşturun; belgeler, katılım ve oylama burada da açılır.', accent: Accent.announce(context)),
            for (final m in rows) Card(child: ListTile(
              leading: IconTile(Icons.account_balance_rounded, Accent.announce(context), size: 40),
              title: Text(m['title'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text('${kindText(m['kind'] as int)} · ${meetingWhen(m['firstAt'] as String?)}\n${m['firstPlace']}'),
              isThreeLine: true,
              trailing: Pill(statusText(m['status'] as int)),
              onTap: () => context.push('/genel-kurul/${m['id']}'),
            )),
          ]));
        },
      ),
    );
  }
}

const _docs = [
  ('call', 'Çağrı yazısı', 'genel-kurul-cagri.pdf'),
  ('delivery', 'Teslim listesi', 'teslim-listesi.pdf'),
  ('hazirun', 'Hazirun cetveli', 'hazirun-cetveli.pdf'),
  ('proxy', 'Vekâletname', 'vekaletname.pdf'),
  ('minutes', 'Tutanak', 'tutanak.pdf'),
];

class MeetingScreen extends ConsumerStatefulWidget {
  const MeetingScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<MeetingScreen> createState() => _MeetingState();
}

class _MeetingState extends ConsumerState<MeetingScreen> {
  Json? _m;
  Json? _att;
  List<Json> _decisions = const [];
  Object? _error;
  bool _busy = false;
  final Map<String, Map<String, String>> _votes = {};
  final Map<String, bool> _voted = {};
  final Map<String, TextEditingController> _texts = {};
  final Map<String, List<TextEditingController>> _totals = {};

  Api get _api => ref.read(apiProvider);
  String _path(String rest) => _api.p('/general-meetings/${widget.id}$rest');

  @override
  void initState() { super.initState(); _load(); }

  @override
  void dispose() {
    for (final c in _texts.values) { c.dispose(); }
    for (final l in _totals.values) { for (final c in l) { c.dispose(); } }
    super.dispose();
  }

  Future<void> _load() async {
    try {
      final m = await _api.get(_path('')) as Json;
      final att = await _api.get(_path('/attendance')) as Json;
      final ds = (await _api.get(_path('/decisions')) as List).cast<Json>();
      if (!mounted) return;
      setState(() { _m = m; _att = att; _setDecisions(ds); _error = null; });
    } catch (e) {
      if (mounted) setState(() => _error = e);
    }
  }

  void _setDecisions(List<Json> ds) {
    final present = defaultVotes(_att?['rows'] as List? ?? const []);
    for (final d in ds) {
      final item = d['item'] as Json;
      final id = item['id'] as String;
      final saved = (d['votes'] as Map?)?.cast<String, dynamic>() ?? const {};
      _votes[id] = {for (final a in present.keys) a: voteNames[saved[a]] ?? 'Yes'};
      _voted[id] = (item['voteMode'] as int) != 0;
      (_texts[id] ??= TextEditingController()).text = (item['decisionText'] as String?) ?? '';
      final r = d['result'] as Json;
      final t = _totals[id] ??= [TextEditingController(), TextEditingController(), TextEditingController()];
      t[0].text = '${r['yes']}'; t[1].text = '${r['no']}'; t[2].text = '${r['abstain']}';
    }
    _decisions = ds;
  }

  Future<void> _run(Future<void> Function() action, [String? done]) async {
    setState(() => _busy = true);
    try {
      await action();
      if (mounted && done != null) toast(context, done);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    } catch (_) {
      if (mounted) toast(context, 'İşlem yapılamadı; bağlantınızı kontrol edin.', error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _mark(Json row, int presence, {String? proxy}) => _run(() async {
        final a = await _api.put(_path('/attendance'), {
          'items': [{'attendeeId': row['id'], 'presence': presence, 'proxyName': presence == 2 ? (proxy ?? row['proxyName']) : null}]
        }) as Json;
        final ds = (await _api.get(_path('/decisions')) as List).cast<Json>();
        if (mounted) setState(() { _att = a; _setDecisions(ds); });
      });

  Future<void> _askProxy(Json row) async {
    final ctl = TextEditingController(text: row['proxyName'] as String? ?? '');
    final name = await showDialog<String>(context: context, builder: (c) => AlertDialog(
      title: Text('${row['block']} / ${row['unitNumber']} vekili'),
      content: TextField(controller: ctl, autofocus: true, decoration: const InputDecoration(labelText: 'Vekilin adı soyadı')),
      actions: [TextButton(onPressed: () => Navigator.pop(c), child: const Text('Vazgeç')), FilledButton(onPressed: () => Navigator.pop(c, ctl.text.trim()), child: const Text('Kaydet'))],
    ));
    ctl.dispose();
    if (name != null) await _mark(row, 2, proxy: name.isEmpty ? null : name);
  }

  Future<void> _saveDecision(Json item) {
    final id = item['id'] as String;
    final text = _texts[id]!.text.trim();
    final marked = _att?['marked'] == true;
    final Json body = _voted[id] != true
        ? {'decisionText': text.isEmpty ? null : text}
        : marked
            ? {'decisionText': text.isEmpty ? null : text, 'votes': [for (final e in _votes[id]!.entries) {'attendeeId': e.key, 'choice': voteNumbers[e.value]}]}
            : {'decisionText': text.isEmpty ? null : text, 'yes': int.tryParse(_totals[id]![0].text) ?? 0, 'no': int.tryParse(_totals[id]![1].text) ?? 0,
                'abstain': int.tryParse(_totals[id]![2].text) ?? 0};
    return _run(() async {
      final ds = (await _api.put(_path('/decisions/$id'), body) as List).cast<Json>();
      if (mounted) setState(() => _setDecisions(ds));
    }, '${item['order']}. madde kaydedildi.');
  }

  @override
  Widget build(BuildContext context) {
    final manager = ref.watch(sessionProvider).isManager;
    final m = _m;
    return Scaffold(
      appBar: AppBar(title: Text(m?['title'] as String? ?? 'Genel kurul')),
      body: m == null
          ? (_error != null ? ListView(children: [EmptyView(icon: Icons.cloud_off_rounded, title: 'Yüklenemedi', text: '$_error')]) : const Center(child: CircularProgressIndicator()))
          : RefreshIndicator(onRefresh: _load, child: ListView(padding: const EdgeInsets.fromLTRB(16, 8, 16, 32), children: [
              Card(child: ListTile(
                title: Text('${kindText(m['kind'] as int)} genel kurul · ${meetingWhen(m['firstAt'] as String?)}'),
                subtitle: Text('${m['firstPlace']}${m['secondAt'] != null ? '\n2. toplantı: ${meetingWhen(m['secondAt'] as String?)}' : ''}'),
                trailing: Pill(statusText(m['status'] as int)),
              )),
              Section(title: 'Belgeler', child: Wrap(spacing: 8, runSpacing: 8, children: [
                for (final d in _docs) OutlinedButton.icon(
                  icon: const Icon(Icons.ios_share_rounded, size: 18), label: Text(d.$2),
                  onPressed: () => shareFile(context, () => _api.bytes(_path('/pdf/${d.$1}')), d.$3),
                ),
              ])),
              if (_att case final a?) ..._attendance(a, manager),
              if (_decisions.isNotEmpty) Section(title: 'Oylama', child: Column(children: [
                Padding(padding: const EdgeInsets.only(bottom: 8), child: Text(
                    _att?['marked'] != true
                        ? 'Katılım işaretlenmediği için oylar toplam sayı olarak girilir.'
                        : 'Her dairenin bir oyu vardır; birden çok dairesi olan malikin oyu tüm oyların üçte birini geçemez (KMK md. 31).',
                    style: TextStyle(color: context.c.text3))),
                for (final d in _decisions) _decisionCard(d, manager),
              ])),
            ])),
    );
  }

  List<Widget> _attendance(Json a, bool manager) {
    final q = (a['quorum'] as Json);
    final rows = (a['rows'] as List).cast<Json>();
    return [
      Section(title: 'Katılım', child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('${quorumLine(q)} (${q['people']}/${q['peopleTotal']})', style: const TextStyle(fontWeight: FontWeight.w700)),
          if (a['showLandShare'] != true) Text('Arsa payları girilmediği için yalnızca kişi sayısı hesaplanıyor.', style: TextStyle(color: context.c.text3, fontSize: 13)),
          if (_m?['heldSession'] == 2) Text('İkinci toplantıda yeter sayı aranmaz.', style: TextStyle(color: context.c.text3, fontSize: 13)),
          for (final w in proxyWarningLines(a)) Padding(padding: const EdgeInsets.only(top: 4),
              child: Text(w, style: TextStyle(color: Theme.of(context).colorScheme.error, fontSize: 13))),
        ]))),
        for (final r in rows) Card(child: Padding(padding: const EdgeInsets.fromLTRB(12, 8, 12, 10), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('${r['block']} / ${r['unitNumber']} · ${r['ownerNames']}', style: const TextStyle(fontWeight: FontWeight.w600)),
          if (r['presence'] == 2 && r['proxyName'] != null) Text('Vekil: ${r['proxyName']}', style: TextStyle(color: context.c.text3, fontSize: 13)),
          const SizedBox(height: 6),
          SegmentedButton<int>(
            segments: const [ButtonSegment(value: 0, label: Text('Yok')), ButtonSegment(value: 1, label: Text('Geldi')), ButtonSegment(value: 2, label: Text('Vekil'))],
            selected: {r['presence'] as int},
            onSelectionChanged: !manager || _busy ? null : (s) => s.first == 2 ? _askProxy(r) : _mark(r, s.first),
            showSelectedIcon: false,
          ),
        ]))),
      ])),
    ];
  }

  Widget _decisionCard(Json d, bool manager) {
    final item = d['item'] as Json;
    final id = item['id'] as String;
    final r = d['result'] as Json;
    final marked = _att?['marked'] == true;
    final rows = ((_att?['rows'] as List?) ?? const []).cast<Json>().where((x) => (x['presence'] as int) != 0);
    return Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      Row(children: [
        Expanded(child: Text('${item['order']}. ${item['title']}', style: const TextStyle(fontWeight: FontWeight.w700))),
        if ((item['voteMode'] as int) != 0) Pill(r['accepted'] == true ? 'Kabul edildi' : 'Kabul edilmedi'),
      ]),
      const SizedBox(height: 8),
      TextField(controller: _texts[id], enabled: manager, maxLines: null, decoration: const InputDecoration(labelText: 'Karar metni')),
      CheckboxListTile(contentPadding: EdgeInsets.zero, value: _voted[id] ?? false, title: const Text('Bu madde oylandı'),
          onChanged: manager ? (v) => setState(() => _voted[id] = v ?? false) : null),
      if (_voted[id] == true && marked && item['voteMode'] == 2)
        Padding(padding: const EdgeInsets.only(bottom: 6), child: Text(
            'Bu madde toplam sayıyla oylandı (${r['yes']} kabul, ${r['no']} ret, ${r['abstain']} çekimser). Kişi kişi kaydederseniz toplamların yerine geçer.',
            style: TextStyle(color: context.c.text3, fontSize: 13))),
      if (_voted[id] == true && marked)
        for (final a in rows) Padding(padding: const EdgeInsets.only(bottom: 6), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text('${a['block']} / ${a['unitNumber']} · ${a['ownerNames']}', style: const TextStyle(fontSize: 13)),
          Wrap(spacing: 6, children: [
            for (final c in voteLabels.entries) ChoiceChip(
              label: Text(c.value), selected: _votes[id]?[a['id']] == c.key,
              onSelected: manager ? (_) => setState(() => (_votes[id] ??= {})[a['id'] as String] = c.key) : null,
            ),
          ]),
        ])),
      if (_voted[id] == true && !marked) Row(children: [
        for (final (i, l) in const ['Kabul', 'Ret', 'Çekimser'].indexed) ...[
          if (i > 0) const SizedBox(width: 8),
          Expanded(child: TextField(controller: _totals[id]![i], enabled: manager, keyboardType: TextInputType.number, decoration: InputDecoration(labelText: l))),
        ],
      ]),
      if ((d['noNames'] as List).isNotEmpty) Text('Ret: ${(d['noNames'] as List).join(', ')}', style: TextStyle(color: context.c.text3, fontSize: 12)),
      if (manager) Align(alignment: Alignment.centerRight, child: TextButton(onPressed: _busy ? null : () => _saveDecision(item), child: const Text('Kaydet'))),
    ])));
  }
}

/// What a resident sees: date, place, agenda, the call letter and, once published, the minutes.
class MeetingResidentScreen extends ConsumerWidget {
  const MeetingResidentScreen({super.key, required this.id});
  final String id;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    String path(String rest) => api.p('/general-meetings/$id/resident$rest');
    return Scaffold(
      appBar: AppBar(title: const Text('Genel kurul')),
      body: CachedLoader<Json>(
        cacheKey: 'meeting-resident-$id',
        load: () async => await api.get(path('')) as Json,
        builder: (context, m, reload) => ListView(padding: const EdgeInsets.all(16), children: [
          Text('${kindText(m['kind'] as int)} genel kurul', style: Theme.of(context).textTheme.titleLarge),
          const SizedBox(height: 8),
          Card(child: ListTile(
            title: Text(meetingWhen(m['firstAt'] as String?)),
            subtitle: Text('${m['firstPlace']}${m['secondAt'] != null ? '\nYeter sayı sağlanamazsa: ${meetingWhen(m['secondAt'] as String?)}, ${m['secondPlace'] ?? m['firstPlace']}' : ''}'),
          )),
          Section(title: 'Gündem', child: Card(child: Padding(padding: const EdgeInsets.all(12), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            for (final (i, a) in (m['agenda'] as List).indexed) Padding(padding: const EdgeInsets.symmetric(vertical: 2), child: Text('${i + 1}. $a')),
          ])))),
          const SizedBox(height: 12),
          OutlinedButton.icon(icon: const Icon(Icons.ios_share_rounded), label: const Text('Çağrı yazısı'),
              onPressed: () => shareFile(context, () => api.bytes(path('/pdf/call')), 'genel-kurul-cagri.pdf')),
          if (m['decisionsPublished'] == true) ...[
            const SizedBox(height: 8),
            FilledButton.icon(icon: const Icon(Icons.ios_share_rounded), label: const Text('Tutanak'),
                onPressed: () => shareFile(context, () => api.bytes(path('/pdf/minutes')), 'tutanak.pdf')),
          ],
        ]),
      ),
    );
  }
}
