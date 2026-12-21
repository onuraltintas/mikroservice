import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/config.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

/// 15.12.2026 (mobil Faz 3b): charging, flats, members, settings.

// ---------------------------------------------------------------- charging

const distributionMethods = {2: 'Toplamı eşit böl', 1: 'Her daireye aynı tutar', 3: 'Arsa payına göre', 4: 'Metrekareye göre', 5: 'Katsayıya göre'};

/// "2026-11" and its Turkish name; the description a new charge gets unless the manager writes one.
String chargeDescription(String typeName, String period) {
  const months = ['Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran', 'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık'];
  final p = period.split('-');
  return '$typeName ${months[int.parse(p[1]) - 1]} ${p[0]}';
}

/// 21.12.2026: what the advances covered when a batch was published, for the success message.
String creditAppliedNote(Object? batch) {
  final b = batch is Map ? batch : const {};
  final amount = (b['creditAppliedMinorUnits'] as num?)?.toInt() ?? 0;
  final units = (b['creditAppliedUnitCount'] as num?)?.toInt() ?? 0;
  return amount > 0 ? ' $units dairede toplam ${money(amount)} avans düşüldü.' : '';
}

/// The request the server takes, from the form's choices.
Map<String, dynamic> chargeRequest({required String typeId, required int method, required int amount, required String period, required DateTime due,
    required String description, required Set<String> blockIds, required Set<String> unitIds, required bool includeVacant, required bool publish}) => {
      'chargeTypeId': typeId, 'method': method, 'amountMinorUnits': amount, 'period': period,
      'dueDate': '${due.year}-${due.month.toString().padLeft(2, '0')}-${due.day.toString().padLeft(2, '0')}',
      'description': description,
      'scope': {'blockIds': blockIds.isEmpty ? null : blockIds.toList(), 'unitIds': unitIds.isEmpty ? null : unitIds.toList(), 'includeVacant': includeVacant},
      'customAmounts': null, 'publish': publish,
    };

class ChargeScreen extends ConsumerStatefulWidget {
  const ChargeScreen({super.key});
  @override
  ConsumerState<ChargeScreen> createState() => _ChargeState();
}

class _ChargeState extends ConsumerState<ChargeScreen> {
  int _v = 0;
  Map<dynamic, Json> _types = const {};

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final manager = ref.watch(sessionProvider).isManager;
    return Scaffold(
      appBar: AppBar(title: const Text('Borçlandırma')),
      floatingActionButton: manager ? FloatingActionButton.extended(
          onPressed: () async { await Navigator.of(context).push(MaterialPageRoute(builder: (_) => const NewChargeScreen())); setState(() => _v++); },
          icon: const Icon(Icons.post_add_rounded), label: const Text('Yeni borçlandırma')) : null,
      // 18.12.2026: batches page by page, newest first from the server (the list stopped at 200).
      body: PagedLoader(
        key: ValueKey(_v),
        pageSize: 30,
        load: (skip, take) async {
          if (skip == 0) _types = {for (final t in ((await api.get(api.p('/charge-types'))) as List).cast<Json>()) t['id']: t};
          return await api.get(api.p('/charge-batches'), query: {'skip': skip, 'take': take}) as List;
        },
        builder: (context, d, more, reload) {
          final batches = d.cast<Json>();
          final types = _types;
          if (batches.isEmpty) return ListView(children: [EmptyView(icon: Icons.post_add_rounded, title: 'Henüz borçlandırma yok', text: 'Aidat, ısınma ya da ek ödemeleri buradan dairelere yazın.', accent: Accent.finance(context))]);
          return ListView(padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [
            if (manager) Card(color: context.c.brandTint, child: ListTile(
              leading: const Icon(Icons.table_view_rounded), title: const Text('Excel’den daire başına tutar'),
              subtitle: const Text('Askı listesi gibi dosyalar web panelde yüklenir'), trailing: const Icon(Icons.open_in_new_rounded),
              onTap: () => launchUrl(Uri.parse('${AppConfig.webBaseUrl}/panel/yonetim/borclandirma'), mode: LaunchMode.externalApplication))),
            for (final b in batches) Card(child: ListTile(
              leading: Container(width: 12, height: 12, decoration: BoxDecoration(shape: BoxShape.circle,
                  color: Color(int.parse('FF${((types[b['chargeTypeId']]?['color'] as String?) ?? '#0F766E').substring(1)}', radix: 16)))),
              title: Text(b['description'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text('${b['lineCount']} daire · son ödeme ${date(b['dueDate'] as String)}'),
              trailing: Column(mainAxisAlignment: MainAxisAlignment.center, crossAxisAlignment: CrossAxisAlignment.end, children: [
                MoneyText(money(b['totalMinorUnits'] as int), size: 14),
                Pill(switch (b['status'] as int) { 1 => 'Taslak', 2 => 'Yayında', 3 => 'İptal', _ => '' },
                    fg: b['status'] == 1 ? context.c.warning : b['status'] == 3 ? context.c.text3 : context.c.success),
              ]),
              onTap: manager ? () => _actions(b, reload) : null,
            )),
            if (more != null) more,
          ]);
        },
      ),
    );
  }

  Future<void> _actions(Json b, Future<void> Function() reload) async {
    final api = ref.read(apiProvider);
    final draft = b['status'] == 1, live = b['status'] == 2;
    final choice = await showModalBottomSheet<String>(context: context, showDragHandle: true, builder: (c) => SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
      ListTile(title: Text(b['description'] as String, style: const TextStyle(fontWeight: FontWeight.w800)), subtitle: Text('${b['lineCount']} daire · ${money(b['totalMinorUnits'] as int)}')),
      if (draft) ListTile(leading: const Icon(Icons.publish_rounded), title: const Text('Yayınla'), subtitle: const Text('Borçlar dairelere yazılır, sakinlere bildirim gider'), onTap: () => Navigator.pop(c, 'publish')),
      if (draft || live) ListTile(leading: Icon(Icons.cancel_rounded, color: c.c.danger), title: const Text('İptal et'),
          subtitle: Text(live ? 'Ödenen kısım dairenin avansına döner' : 'Taslak silinir'), onTap: () => Navigator.pop(c, 'cancel')),
    ])));
    try {
      if (choice == 'publish') {
        final r = await api.post(api.p('/charge-batches/${b['id']}/publish'));
        if (mounted) toast(context, 'Yayınlandı.${creditAppliedNote(r)}');
      } else if (choice == 'cancel') {
        if (!mounted) return;
        final reason = await askReason(context, 'Borçlandırma iptal edilsin mi?', confirm: 'İptal et', danger: true);
        if (reason == null) return;
        await api.post(api.p('/charge-batches/${b['id']}/cancel'), {'reason': reason});
        if (mounted) toast(context, 'İptal edildi.');
      } else {
        return;
      }
      await reload();
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

class NewChargeScreen extends ConsumerStatefulWidget {
  const NewChargeScreen({super.key});
  @override
  ConsumerState<NewChargeScreen> createState() => _NewChargeState();
}

class _NewChargeState extends ConsumerState<NewChargeScreen> {
  List<Json>? _types;
  List<Json> _blocks = const [];
  String? _type;
  int _method = 2;
  final _amount = TextEditingController();
  final _description = TextEditingController();
  bool _descriptionEdited = false;
  late PeriodRange _period = PeriodRange.thisMonth();
  late DateTime _due = DateTime(_period.from.year, _period.from.month, 15);
  final _blockIds = <String>{};
  bool _includeVacant = true;
  Json? _preview;
  bool _busy = false;

  @override
  void initState() { super.initState(); _load(); }

  Future<void> _load() async {
    final api = ref.read(apiProvider);
    try {
      final r = await Future.wait([api.get(api.p('/charge-types')), api.get(api.p('/structure'))]);
      final types = (r[0] as List).cast<Json>().where((t) => t['isActive'] == true).toList()..sort((a, b) => (a['sortOrder'] as int).compareTo(b['sortOrder'] as int));
      setState(() {
        _types = types;
        _type = types.firstOrNull?['id'] as String?;
        _blocks = ((r[1] as Json)['blocks'] as List).cast<Json>();
        _fillDescription();
      });
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  String get _periodKey => _period.periodKey ?? '${_period.from.year}-${_period.from.month.toString().padLeft(2, '0')}';
  void _fillDescription() {
    if (_descriptionEdited || _type == null) return;
    final t = _types!.firstWhere((t) => t['id'] == _type);
    _description.text = chargeDescription(t['name'] as String, _periodKey);
  }

  Map<String, dynamic>? _request(bool publish) {
    final minor = parseMoney(_amount.text);
    if (_type == null || minor == null || minor <= 0 || _description.text.trim().isEmpty) return null;
    return chargeRequest(typeId: _type!, method: _method, amount: minor, period: _periodKey, due: _due, description: _description.text.trim(),
        blockIds: _blockIds, unitIds: const {}, includeVacant: _includeVacant, publish: publish);
  }

  Future<void> _doPreview() async {
    final body = _request(false);
    if (body == null) { toast(context, 'Tür, tutar ve açıklama gerekli.', error: true); return; }
    setState(() => _busy = true);
    final api = ref.read(apiProvider);
    try {
      final p = await api.post(api.p('/charges/preview'), body) as Json;
      if (mounted) setState(() => _preview = p);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
    if (mounted) setState(() => _busy = false);
  }

  Future<void> _save(bool publish) async {
    final body = _request(publish);
    if (body == null) return;
    if (publish && !await confirm(context, 'Borçlar yazılsın mı?', '${(_preview!['lines'] as List).length} daireye toplam ${money(_preview!['totalMinorUnits'] as int)} yazılır ve sakinlere bildirim gider.', ok: 'Yayınla')) return;
    setState(() => _busy = true);
    final api = ref.read(apiProvider);
    try {
      final r = await api.post(api.p('/charges'), body);
      if (mounted) { toast(context, publish ? 'Borçlar yazıldı.${creditAppliedNote(r)}' : 'Taslak kaydedildi.'); Navigator.of(context).pop(); }
    } on ApiError catch (e) {
      if (mounted) { toast(context, e.message, error: true); setState(() => _busy = false); }
    }
  }

  @override
  Widget build(BuildContext context) {
    final types = _types;
    return Scaffold(
      appBar: AppBar(title: const Text('Yeni borçlandırma')),
      body: types == null ? const SkeletonList(rows: 5) : ListView(padding: const EdgeInsets.all(16), children: [
        Text('Ne yazılacak?', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 8),
        Wrap(spacing: 8, runSpacing: 8, children: [for (final t in types) ChoiceChip(label: Text(t['name'] as String), selected: _type == t['id'],
            onSelected: (_) => setState(() { _type = t['id'] as String; _preview = null; _fillDescription(); }))]),
        const SizedBox(height: 16),
        Text('Nasıl paylaştırılacak?', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 8),
        Wrap(spacing: 8, runSpacing: 8, children: [for (final e in distributionMethods.entries) ChoiceChip(label: Text(e.value), selected: _method == e.key,
            onSelected: (_) => setState(() { _method = e.key; _preview = null; }))]),
        const SizedBox(height: 12),
        TextField(controller: _amount, keyboardType: const TextInputType.numberWithOptions(decimal: true), onChanged: (_) => setState(() => _preview = null),
            decoration: InputDecoration(labelText: _method == 1 ? 'Daire başına tutar (₺)' : 'Toplam tutar (₺)')),
        const SizedBox(height: 12),
        Row(children: [
          Expanded(child: OutlinedButton.icon(icon: const Icon(Icons.calendar_month_rounded), label: Text(_period.label), onPressed: () async {
            final p = await pickPeriod(context, _period);
            if (p != null) setState(() { _period = PeriodRange.month(p.from.year, p.from.month); _due = DateTime(p.from.year, p.from.month, 15); _preview = null; _fillDescription(); });
          })),
          const SizedBox(width: 8),
          Expanded(child: OutlinedButton.icon(icon: const Icon(Icons.event_rounded), label: Text('Son ödeme ${_due.day}.${_due.month}.${_due.year}'), onPressed: () async {
            final d = await showDatePicker(context: context, initialDate: _due, firstDate: DateTime(2020), lastDate: DateTime(DateTime.now().year + 2), locale: const Locale('tr', 'TR'));
            if (d != null) setState(() { _due = d; _preview = null; });
          })),
        ]),
        const SizedBox(height: 12),
        TextField(controller: _description, onChanged: (_) { _descriptionEdited = true; setState(() => _preview = null); }, decoration: const InputDecoration(labelText: 'Açıklama')),
        if (_blocks.length > 1) ...[
          const SizedBox(height: 16),
          Text('Hangi bloklar?', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 8),
          Wrap(spacing: 8, runSpacing: 8, children: [
            FilterChip(label: const Text('Tümü'), selected: _blockIds.isEmpty, onSelected: (_) => setState(() { _blockIds.clear(); _preview = null; })),
            for (final b in _blocks) FilterChip(label: Text(b['name'] as String), selected: _blockIds.contains(b['id']),
                onSelected: (v) => setState(() { v ? _blockIds.add(b['id'] as String) : _blockIds.remove(b['id']); _preview = null; })),
          ]),
        ],
        SwitchListTile(contentPadding: EdgeInsets.zero, value: _includeVacant, onChanged: (v) => setState(() { _includeVacant = v; _preview = null; }),
            title: const Text('Boş dairelere de yaz'), subtitle: const Text('Boş dairenin borcu kat malikine yazılır')),
        const SizedBox(height: 8),
        if (_preview == null) FilledButton.icon(onPressed: _busy ? null : _doPreview, icon: const Icon(Icons.visibility_rounded), label: const Text('Önizle'))
        else ...[
          Card(child: Padding(padding: const EdgeInsets.all(16), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Row(children: [
              Text('${(_preview!['lines'] as List).length} daire', style: TextStyle(color: context.c.text3, fontWeight: FontWeight.w600)),
              const Spacer(), MoneyText(money(_preview!['totalMinorUnits'] as int), size: 18),
            ]),
            for (final w in (_preview!['warnings'] as List).cast<String>()) Padding(padding: const EdgeInsets.only(top: 8),
                child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [Icon(Icons.info_rounded, size: 18, color: context.c.warning), const SizedBox(width: 6), Expanded(child: Text(w))])),
            const Divider(height: 24),
            for (final l in (_preview!['lines'] as List).cast<Json>().take(80)) Padding(padding: const EdgeInsets.symmetric(vertical: 3), child: Row(children: [
              Expanded(child: Text('${l['blockName']} / ${l['unitNumber']} · ${l['debtorName']}', overflow: TextOverflow.ellipsis)),
              MoneyText(money(l['amountMinorUnits'] as int), size: 14, weight: FontWeight.w600),
            ])),
            if ((_preview!['lines'] as List).length > 80) Text('… ve ${(_preview!['lines'] as List).length - 80} daire daha', style: TextStyle(color: context.c.text3)),
          ]))),
          const SizedBox(height: 8),
          Row(children: [
            Expanded(child: OutlinedButton(onPressed: _busy ? null : () => _save(false), child: const Text('Taslak kaydet'))),
            const SizedBox(width: 8),
            Expanded(child: FilledButton(onPressed: _busy ? null : () => _save(true), child: const Text('Yayınla'))),
          ]),
        ],
      ]),
    );
  }
}

// ---------------------------------------------------------------- flats

class UnitsScreen extends ConsumerStatefulWidget {
  const UnitsScreen({super.key});
  @override
  ConsumerState<UnitsScreen> createState() => _UnitsState();
}

class _UnitsState extends ConsumerState<UnitsScreen> {
  String _q = '';
  String? _block;
  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Daireler ve sakinler')),
      body: CachedLoader<Json>(
        cacheKey: 'structure-${ref.watch(sessionProvider).siteId}',
        load: () async => await api.get(api.p('/structure')) as Json,
        builder: (context, s, reload) {
          final blocks = (s['blocks'] as List).cast<Json>();
          final q = _q.toLowerCase();
          final units = [
            for (final b in blocks) if (_block == null || b['name'] == _block) for (final u in (b['units'] as List).cast<Json>())
              if (q.isEmpty || '${b['name']} ${u['unitNumber']} ${(u['activeOccupancies'] as List).map((o) => o['fullName']).join(' ')}'.toLowerCase().contains(q)) u,
          ];
          return Column(children: [
            FilterBar(search: _q, onSearch: (v) => setState(() => _q = v), filters: [
              if (blocks.length > 1) FilterSpec(label: 'Blok', icon: Icons.apartment_rounded, value: _block,
                  onTap: () async { final v = await pickOne(context, 'Blok', {for (final b in blocks) b['name'] as String: b['name'] as String}, _block); if (v != null) setState(() => _block = v.isEmpty ? null : v); },
                  onClear: () => setState(() => _block = null)),
            ]),
            Expanded(child: RefreshIndicator(onRefresh: reload, child: ListView.builder(padding: const EdgeInsets.fromLTRB(16, 4, 16, 24), itemCount: units.length, itemBuilder: (_, i) {
              final u = units[i];
              final people = (u['activeOccupancies'] as List).cast<Json>();
              return Card(child: ListTile(
                leading: IconTile(people.isEmpty ? Icons.door_front_door_outlined : Icons.home_rounded, Accent.structure(context), size: 40),
                title: Text('${u['blockName']} / ${u['unitNumber']}', style: const TextStyle(fontWeight: FontWeight.w700)),
                subtitle: Text(people.isEmpty ? 'Boş' : people.map((o) => '${o['fullName']} (${o['role'] == 1 ? 'malik' : 'kiracı'})').join(', '), maxLines: 2, overflow: TextOverflow.ellipsis),
                trailing: const Icon(Icons.chevron_right_rounded),
                onTap: () => context.push('/daire/${u['id']}'),
              ));
            }))),
          ]);
        },
      ),
    );
  }
}

// ---------------------------------------------------------------- members

class MembersScreen extends ConsumerStatefulWidget {
  const MembersScreen({super.key});
  @override
  ConsumerState<MembersScreen> createState() => _MembersState();
}

class _MembersState extends ConsumerState<MembersScreen> {
  int _v = 0;
  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Üyeler ve davetler')),
      floatingActionButton: FloatingActionButton.extended(onPressed: _invite, icon: const Icon(Icons.person_add_alt_1_rounded), label: const Text('Davet et')),
      body: Loader<List<dynamic>>(
        key: ValueKey(_v),
        load: () => Future.wait([api.get(api.p('/members')), api.get(api.p('/join-requests'))]),
        builder: (context, d, reload) {
          final m = d[0] as Json;
          final members = (m['members'] as List).cast<Json>()..sort((a, b) => (a['role'] as int).compareTo(b['role'] as int));
          final invitations = (m['pendingInvitations'] as List).cast<Json>();
          final requests = (d[1] as List).cast<Json>().where((r) => r['status'] == 1).toList();
          return ListView(padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [
            if (requests.isNotEmpty) Section(title: 'Katılma istekleri (${requests.length})', child: Card(child: Column(children: [
              for (final r in requests) ListTile(
                leading: IconTile(Icons.how_to_reg_rounded, Accent.notice(context), size: 40),
                title: Text(r['fullName'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
                subtitle: Text('${Role.labels[r['requestedRole']] ?? ''} · ${r['blockName'] ?? ''} ${r['unitNumber']}${r['note'] != null ? '\n“${r['note']}”' : ''}'),
                isThreeLine: r['note'] != null,
                trailing: Row(mainAxisSize: MainAxisSize.min, children: [
                  IconButton(tooltip: 'Reddet', icon: Icon(Icons.close_rounded, color: context.c.danger), onPressed: () => _review(r, false)),
                  IconButton.filled(tooltip: 'Onayla', icon: const Icon(Icons.check_rounded), onPressed: () => _review(r, true)),
                ])),
            ]))),
            Section(title: 'Üyeler (${members.length})', child: Card(child: Column(children: [
              for (final x in members) ListTile(
                leading: IconTile(Icons.person_rounded, Accent.member(context), size: 38),
                title: Text(x['fullName'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
                subtitle: Text([Role.labels[x['role']], x['phoneNumber'], x['email']].where((e) => e != null).join(' · ')),
                trailing: x['phoneNumber'] == null ? null : IconButton(tooltip: 'Ara', icon: const Icon(Icons.call_rounded),
                    onPressed: () => launchUrl(Uri(scheme: 'tel', path: x['phoneNumber'] as String)))),
            ]))),
            if (invitations.isNotEmpty) Section(title: 'Bekleyen davetler', child: Card(child: Column(children: [
              for (final i in invitations) ListTile(
                leading: const Icon(Icons.mail_outline_rounded),
                title: Text(i['email'] as String),
                subtitle: Text('${Role.labels[i['role']] ?? ''} · ${date((i['expiresAtUtc'] as String).substring(0, 10))} tarihine kadar')),
            ]))),
          ]);
        },
      ),
    );
  }

  Future<void> _review(Json r, bool approve) async {
    String? reason;
    if (!approve) {
      reason = await askReason(context, 'İstek reddedilsin mi?', confirm: 'Reddet', danger: true);
      if (reason == null) return;
    }
    final api = ref.read(apiProvider);
    try {
      await api.post(api.p('/join-requests/${r['id']}/review'), {'approve': approve, 'assignedUnitId': r['unitId'], 'rejectionReason': reason});
      if (mounted) { toast(context, approve ? 'Onaylandı.' : 'Reddedildi.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  Future<void> _invite() async {
    final api = ref.read(apiProvider);
    List<Json> units = const [];
    try {
      final s = await api.get(api.p('/structure')) as Json;
      units = [for (final b in (s['blocks'] as List).cast<Json>()) ...(b['units'] as List).cast<Json>()];
    } catch (_) {}
    if (!mounted) return;
    final email = TextEditingController();
    var role = Role.owner;
    String? unit;
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Davet et', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        TextField(controller: email, keyboardType: TextInputType.emailAddress, autofillHints: const [AutofillHints.email], decoration: const InputDecoration(labelText: 'E-posta')),
        const SizedBox(height: 12),
        Wrap(spacing: 8, runSpacing: 8, children: [for (final r in const [Role.owner, Role.tenant, Role.board, Role.auditor, Role.staff])
          ChoiceChip(label: Text(Role.labels[r]!), selected: role == r, onSelected: (_) => set(() => role = r))]),
        if (role == Role.owner || role == Role.tenant) ...[
          const SizedBox(height: 12),
          DropdownButtonFormField<String>(initialValue: unit, decoration: const InputDecoration(labelText: 'Daire'), isExpanded: true,
              items: [for (final u in units) DropdownMenuItem(value: u['id'] as String, child: Text('${u['blockName']} / ${u['unitNumber']}'))],
              onChanged: (v) => set(() => unit = v)),
        ],
        const SizedBox(height: 14),
        FilledButton.icon(onPressed: () => Navigator.pop(c, true), icon: const Icon(Icons.send_rounded), label: const Text('Daveti gönder')),
      ]))));
    if (ok != true) return;
    if (!email.text.contains('@') || ((role == Role.owner || role == Role.tenant) && unit == null)) {
      if (mounted) toast(context, 'E-posta ve sakin için daire gerekli.', error: true);
      return;
    }
    try {
      await api.post(api.p('/invitations'), {'email': email.text.trim(), 'role': role, 'unitId': unit, 'validDays': 14});
      if (mounted) { toast(context, 'Davet e-postayla gönderildi.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

// ---------------------------------------------------------------- settings

/// Settings stay on the web panel (long forms); this screen opens the right page there.
class SettingsScreen extends StatelessWidget {
  const SettingsScreen({super.key});
  static const items = [
    ('Finans ayarları', 'Gecikme faizi, ödeme sırası, taşınma kuralı', Icons.percent_rounded, '/panel/yonetim/ayarlar'),
    ('Borç türleri ve muafiyetler', 'Aidat, ısınma; yönetici dairesi muafiyeti', Icons.category_rounded, '/panel/yonetim/borclandirma'),
    ('Düzenli borçlandırma', 'Her ay kendiliğinden yazılan aidat', Icons.event_repeat_rounded, '/panel/yonetim/borclandirma'),
    ('Hesaplar ve kartla ödeme', 'Banka hesapları, IBAN, kart komisyonu', Icons.account_balance_rounded, '/panel/yonetim/ayarlar'),
    ('Bildirim ve SMS', 'Hatırlatma günleri, SMS hakkı', Icons.sms_rounded, '/panel/yonetim/ayarlar'),
    ('Bloklar ve daireler', 'Yeni blok, daire ekleme, Excel’den aktarma', Icons.apartment_rounded, '/panel/yonetim/yapi'),
  ];
  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Site ayarları')),
        body: ListView(padding: const EdgeInsets.all(16), children: [
          Padding(padding: const EdgeInsets.fromLTRB(4, 0, 4, 12), child: Text('Ayarlar uzun formlar olduğu için web panelde açılır; telefonda da çalışır.', style: TextStyle(color: context.c.text3))),
          Card(child: Column(children: [for (final (title, hint, icon, path) in items) ListTile(
            leading: Icon(icon, color: context.c.brand), title: Text(title, style: const TextStyle(fontWeight: FontWeight.w700)), subtitle: Text(hint),
            trailing: Icon(Icons.open_in_new_rounded, color: context.c.text3),
            onTap: () => launchUrl(Uri.parse('${AppConfig.webBaseUrl}$path'), mode: LaunchMode.externalApplication))])),
        ]),
      );
}
