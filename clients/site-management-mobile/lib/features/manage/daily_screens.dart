import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';
import '../payments/bank_share.dart';
import 'debtor_files.dart';
import 'quick_collect.dart';
import 'resident_change.dart';

/// 15.12.2026 (mobil Faz 3a): the manager's daily work — who owes, one flat's card, collecting, expenses.

// ---------------------------------------------------------------- debtors

/// How the debtor list can be narrowed; pure so it is tested.
class DebtorFilter {
  // 19.12.2026: everyone who owes, as the home card counts them; it used to open on the late payers only.
  const DebtorFilter({this.show = 'debt', this.block, this.bucket, this.query = '', this.sort = 'amount'});
  final String show; // late | debt | all
  final String? block;
  final String? bucket;
  final String query;
  final String sort; // amount | days | unit

  DebtorFilter copy({String? show, String? block, String? bucket, String? query, String? sort, bool clearBlock = false, bool clearBucket = false}) =>
      DebtorFilter(show: show ?? this.show, block: clearBlock ? null : block ?? this.block, bucket: clearBucket ? null : bucket ?? this.bucket,
          query: query ?? this.query, sort: sort ?? this.sort);

  List<Json> apply(List<Json> rows) {
    final q = query.toLowerCase();
    final list = rows.where((r) {
      final balance = r['balanceMinorUnits'] as int;
      if (show == 'late' && !(balance > 0 && (r['maxOverdueDays'] as int) > 0)) return false;
      if (show == 'debt' && balance <= 0) return false;
      if (block != null && r['blockName'] != block) return false;
      if (bucket != null && r['agingBucket'] != bucket) return false;
      return q.isEmpty || '${r['blockName']} ${r['unitNumber']} ${r['primaryResidentName'] ?? ''}'.toLowerCase().contains(q);
    }).toList();
    int unit(Json a, Json b) {
      final c = (a['blockName'] as String).compareTo(b['blockName'] as String);
      if (c != 0) return c;
      final na = int.tryParse(a['unitNumber'] as String), nb = int.tryParse(b['unitNumber'] as String);
      return na != null && nb != null ? na.compareTo(nb) : (a['unitNumber'] as String).compareTo(b['unitNumber'] as String);
    }
    list.sort(switch (sort) {
      'days' => (a, b) => (b['maxOverdueDays'] as int).compareTo(a['maxOverdueDays'] as int),
      'unit' => unit,
      _ => (a, b) => (b['balanceMinorUnits'] as int).compareTo(a['balanceMinorUnits'] as int),
    });
    return list;
  }
}

class DebtorsScreen extends ConsumerStatefulWidget {
  const DebtorsScreen({super.key, this.remind = false});
  /// 15.12.2026: opened from the home card's "Hatırlat", the list starts in selection mode.
  final bool remind;
  @override
  ConsumerState<DebtorsScreen> createState() => _DebtorsState();
}

class _DebtorsState extends ConsumerState<DebtorsScreen> {
  var _f = const DebtorFilter();
  static const _show = {'late': 'Gecikenler', 'debt': 'Borcu olanlar', 'all': 'Tüm daireler'};
  static const _sort = {'amount': 'Borca göre', 'days': 'Gecikmeye göre', 'unit': 'Daireye göre'};
  static const _buckets = ['0–30 Gün', '31–60 Gün', '61–90 Gün', '90+ Gün'];
  // 15.12.2026: selection mode for a reminder to chosen debtors.
  bool _select = false;
  bool _autoSelected = false;
  final _picked = <String>{};
  List<Json> _rows = const [];

  bool _owes(Json r) => (r['balanceMinorUnits'] as int) > 0;

  void _startSelect() => setState(() {
        _select = true;
        _picked..clear()..addAll(_rows.where((r) => _owes(r) && (r['maxOverdueDays'] as int) > 0).map((r) => r['unitId'] as String));
      });

  Future<void> _send() async {
    var push = true, email = true, sms = false;
    final note = TextEditingController();
    final go = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 20, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Hatırlatma · ${_picked.length} daire', style: Theme.of(c).textTheme.titleLarge),
        const SizedBox(height: 6),
        SwitchListTile(contentPadding: EdgeInsets.zero, value: push, onChanged: (v) => set(() => push = v), title: const Text('Uygulama bildirimi')),
        SwitchListTile(contentPadding: EdgeInsets.zero, value: email, onChanged: (v) => set(() => email = v), title: const Text('E-posta')),
        SwitchListTile(contentPadding: EdgeInsets.zero, value: sms, onChanged: (v) => set(() => sms = v), title: const Text('SMS'),
            subtitle: const Text('Site SMS hakkı açıksa gönderilir')),
        Text('Uygulama hesabı olmayan sakinlere kişisel ödeme bağlantısı e-posta ya da SMS ile gider.', style: TextStyle(color: c.c.text3, fontSize: 12)),
        const SizedBox(height: 10),
        TextField(controller: note, maxLength: 300, maxLines: 3, decoration: const InputDecoration(labelText: 'Not (isteğe bağlı)')),
        const SizedBox(height: 8),
        FilledButton.icon(onPressed: push || email || sms ? () => Navigator.pop(c, true) : null, icon: const Icon(Icons.send_rounded), label: const Text('Gönder')),
      ])))));
    if (go != true || !mounted) return;
    if (!await confirm(context, 'Borç hatırlatması', '${_picked.length} daireye hatırlatma gönderilsin mi?', ok: 'Gönder')) return;
    final api = ref.read(apiProvider);
    try {
      final r = await api.post(api.p('/debt-reminders'), {'unitIds': _picked.toList(), 'push': push, 'email': email, 'sms': sms,
        'note': note.text.trim().isEmpty ? null : note.text.trim()}) as Json;
      if (!mounted) return;
      toast(context, debtReminderResultMessage(r, smsRequested: sms));
      setState(() { _select = false; _picked.clear(); });
    } on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final manager = ref.watch(sessionProvider).isManager;
    return Scaffold(
      appBar: AppBar(title: Text(_select ? '${_picked.length} daire seçildi' : 'Borçlular'), actions: [
        if (!_select) IconButton(tooltip: 'Borç dosyaları (Excel)', icon: const Icon(Icons.file_download_rounded), onPressed: () => showDebtorFiles(context, ref)),
        if (manager && !_select) IconButton(tooltip: 'Borçlulara hatırlat', icon: const Icon(Icons.notifications_active_rounded), onPressed: _startSelect),
        if (_select) TextButton(onPressed: () => setState(() { _select = false; _picked.clear(); }), child: const Text('Vazgeç')),
      ]),
      bottomNavigationBar: _select ? SafeArea(child: Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 8), child: FilledButton.icon(
          onPressed: _picked.isEmpty ? null : _send, icon: const Icon(Icons.send_rounded), label: Text('${_picked.length} daireye hatırlat')))) : null,
      body: CachedLoader<List<dynamic>>(
        cacheKey: 'debtors-${ref.watch(sessionProvider).siteId}',
        load: () async => await api.get(api.p('/reports/unit-balances')) as List,
        builder: (context, data, reload) {
          final rows = data.cast<Json>();
          _rows = rows;
          if (widget.remind && manager && !_autoSelected) {
            _autoSelected = true;
            WidgetsBinding.instance.addPostFrameCallback((_) { if (mounted) _startSelect(); });
          }
          final blocks = rows.map((r) => r['blockName'] as String).toSet().toList()..sort();
          final shown = _f.apply(rows);
          final total = shown.fold<int>(0, (s, r) => s + (r['balanceMinorUnits'] as int));
          return Column(children: [
            FilterBar(search: _f.query, onSearch: (v) => setState(() => _f = _f.copy(query: v)), filters: [
              FilterSpec(label: 'Göster', icon: Icons.filter_list_rounded, value: _show[_f.show],
                  onTap: () async { final v = await pickOne(context, 'Göster', _show, _f.show); if (v != null && v.isNotEmpty) setState(() => _f = _f.copy(show: v)); }),
              if (blocks.length > 1) FilterSpec(label: 'Blok', icon: Icons.apartment_rounded, value: _f.block,
                  onTap: () async { final v = await pickOne(context, 'Blok', {for (final b in blocks) b: b}, _f.block); if (v != null) setState(() => _f = v.isEmpty ? _f.copy(clearBlock: true) : _f.copy(block: v)); },
                  onClear: () => setState(() => _f = _f.copy(clearBlock: true))),
              FilterSpec(label: 'Gecikme', icon: Icons.hourglass_bottom_rounded, value: _f.bucket,
                  onTap: () async { final v = await pickOne(context, 'Gecikme', {for (final b in _buckets) b: b}, _f.bucket); if (v != null) setState(() => _f = v.isEmpty ? _f.copy(clearBucket: true) : _f.copy(bucket: v)); },
                  onClear: () => setState(() => _f = _f.copy(clearBucket: true))),
              FilterSpec(label: 'Sıra', icon: Icons.sort_rounded, value: _sort[_f.sort],
                  onTap: () async { final v = await pickOne(context, 'Sıralama', _sort, _f.sort); if (v != null && v.isNotEmpty) setState(() => _f = _f.copy(sort: v)); }),
            ]),
            Padding(padding: const EdgeInsets.fromLTRB(20, 4, 20, 4), child: Row(children: [
              Text('${shown.length} daire', style: TextStyle(color: context.c.text3, fontWeight: FontWeight.w600)),
              const Spacer(),
              MoneyText(money(total), danger: total > 0),
            ])),
            if (_select) Padding(padding: const EdgeInsets.symmetric(horizontal: 12), child: Row(children: [
              TextButton(onPressed: () => setState(() => _picked.addAll(shown.where(_owes).map((r) => r['unitId'] as String))), child: const Text('Tümünü seç')),
              TextButton(onPressed: () => setState(_picked.clear), child: const Text('Hiçbiri')),
            ])),
            Expanded(child: RefreshIndicator(onRefresh: reload, child: shown.isEmpty
                ? ListView(children: [EmptyView(icon: Icons.check_circle_rounded, title: 'Bu süzgeçte daire yok', accent: Accent.finance(context))])
                : ListView.builder(padding: const EdgeInsets.fromLTRB(16, 4, 16, 24), itemCount: shown.length, itemBuilder: (_, i) {
                    final r = shown[i];
                    final late = r['maxOverdueDays'] as int;
                    final id = r['unitId'] as String;
                    final label = '${r['blockName']} / ${r['unitNumber']}';
                    final owes = _owes(r);
                    if (_select) {
                      return Card(child: CheckboxListTile(
                        value: _picked.contains(id),
                        onChanged: owes ? (v) => setState(() => v == true ? _picked.add(id) : _picked.remove(id)) : null,
                        controlAffinity: ListTileControlAffinity.leading,
                        title: Text(label, style: const TextStyle(fontWeight: FontWeight.w700)),
                        subtitle: Text('${r['primaryResidentName'] ?? 'Boş'}${late > 0 ? ' · $late gün' : ''}', maxLines: 1, overflow: TextOverflow.ellipsis),
                        secondary: MoneyText(money(r['balanceMinorUnits'] as int), danger: late > 0),
                      ));
                    }
                    return Card(child: InkWell(
                      borderRadius: BorderRadius.circular(16),
                      onTap: () => context.push('/daire/$id'),
                      child: Padding(padding: const EdgeInsets.fromLTRB(16, 12, 10, 12), child: Row(children: [
                        Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                          Text(label, style: const TextStyle(fontWeight: FontWeight.w700), maxLines: 1, overflow: TextOverflow.ellipsis),
                          Text('${r['primaryResidentName'] ?? 'Boş'}${late > 0 ? ' · $late gün' : ''}', maxLines: 1, overflow: TextOverflow.ellipsis,
                              style: TextStyle(fontSize: 13, color: late > 0 ? context.c.danger : context.c.text3)),
                        ])),
                        const SizedBox(width: 8),
                        MoneyText(money(r['balanceMinorUnits'] as int), danger: late > 0),
                        // 15.12.2026: collect here; the sheet starts at the whole debt and takes any amount.
                        if (manager && owes) ...[
                          const SizedBox(width: 8),
                          FilledButton.tonal(style: FilledButton.styleFrom(minimumSize: const Size(0, 40), padding: const EdgeInsets.symmetric(horizontal: 14)),
                              onPressed: () async { if (await showCollectSheet(context, ref, unitId: id, label: label)) await reload(); },
                              child: const Text('Tahsil et')),
                        ],
                      ])),
                    ));
                  }))),
          ]);
        },
      ),
    );
  }
}

// ---------------------------------------------------------------- one flat

const occupancyRole = {1: 'Kat maliki', 2: 'Kiracı'};

/// Phone links for a person; null when there is no number.
({Uri call, Uri sms, Uri whatsapp})? phoneLinks(String? phone, {String text = ''}) {
  final digits = (phone ?? '').replaceAll(RegExp(r'\D'), '');
  if (digits.length < 10) return null;
  final national = digits.substring(digits.length - 10);
  final e164 = '90$national';
  return (
    call: Uri(scheme: 'tel', path: '+$e164'),
    sms: Uri(scheme: 'sms', path: '+$e164', queryParameters: text.isEmpty ? null : {'body': text}),
    whatsapp: Uri.https('wa.me', '/$e164', text.isEmpty ? null : {'text': text}),
  );
}

class UnitScreen extends ConsumerStatefulWidget {
  const UnitScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<UnitScreen> createState() => _UnitState();
}

class _UnitState extends ConsumerState<UnitScreen> {
  int _v = 0;
  /// 18.12.2026: how many debts the list shows (60 more per tap) and the older messages read after the first 100.
  int _shown = 60;
  List<Json> _older = [];
  bool _olderMore = false, _olderBusy = false;

  Future<void> _moreMessages(int loaded) async {
    final api = ref.read(apiProvider);
    setState(() => _olderBusy = true);
    try {
      final page = ((await api.get(api.p('/units/${widget.id}/messages'), query: {'skip': loaded, 'take': 100})) as List).cast<Json>();
      if (mounted) setState(() { _older = [..._older, ...page]; _olderMore = page.length == 100; _olderBusy = false; });
    } catch (e) {
      if (mounted) { setState(() => _olderBusy = false); toast(context, e is ApiError ? e.message : 'Yüklenemedi.', error: true); }
    }
  }

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final s = ref.watch(sessionProvider);
    return DefaultTabController(length: 3, child: Scaffold(
      appBar: AppBar(title: const Text('Daire'), bottom: const TabBar(tabs: [Tab(text: 'Hesap'), Tab(text: 'Kişiler'), Tab(text: 'Gönderilenler')])),
      body: Loader<List<dynamic>>(
        key: ValueKey(_v),
        load: () { _older = []; _olderMore = false; return Future.wait([
          api.get(api.p('/units/${widget.id}/account')),
          api.get(api.p('/units/${widget.id}/residents')),
          api.get(api.p('/units/${widget.id}/messages')),
          api.get(api.p('/reports/unit-balances')),
        ]); },
        builder: (context, d, reload) {
          final account = d[0] as Json;
          final people = (d[1] as List).cast<Json>();
          final first = (d[2] as List).cast<Json>();
          final messages = [...first, ..._older];
          final moreMessages = _older.isEmpty ? first.length == 100 : _olderMore;
          final row = (d[3] as List).cast<Json>().where((r) => r['unitId'] == widget.id).firstOrNull;
          final name = row == null ? 'Daire' : '${row['blockName']} / ${row['unitNumber']}';
          final charges = (account['charges'] as List).cast<Json>()..sort((a, b) => (b['dueDate'] as String).compareTo(a['dueDate'] as String));
          final open = account['openMinorUnits'] as int, overdue = account['overdueMinorUnits'] as int, credit = account['creditMinorUnits'] as int;
          final reminder = open > 0 ? '$name için ${money(open)} ödenmemiş aidat/borç görünüyor. Ödemeyi OnAl Site Takip uygulamasından ya da site hesabına havaleyle yapabilirsiniz.' : '';
          return TabBarView(children: [
            ListView(padding: const EdgeInsets.all(16), children: [
              Card(child: Padding(padding: const EdgeInsets.all(16), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(name, style: Theme.of(context).textTheme.titleLarge),
                const SizedBox(height: 8),
                Row(children: [
                  Expanded(child: _Figure('Açık borç', money(open), danger: open > 0)),
                  const SizedBox(width: 10),
                  Expanded(child: _Figure('Geciken', money(overdue), danger: overdue > 0)),
                  const SizedBox(width: 10),
                  Expanded(child: _Figure('Avans', money(credit))),
                ]),
                if (s.isManager) ...[
                  const SizedBox(height: 12),
                  FilledButton.icon(onPressed: () async { if (await showCollectSheet(context, ref, unitId: widget.id, label: name)) setState(() => _v++); },
                      icon: const Icon(Icons.volunteer_activism_rounded), label: const Text('Tahsil et')),
                ],
                if (open > 0) ...[
                  const SizedBox(height: 8),
                  OutlinedButton.icon(onPressed: () => shareUnitDebt(context, ref, widget.id),
                      icon: const Icon(Icons.table_chart_rounded), label: const Text('Borç dosyası (Excel)')),
                ],
                if (s.isManager) ...[
                  const SizedBox(height: 8),
                  OutlinedButton.icon(onPressed: () => shareUnitBank(context, ref, widget.id, name, open),
                      icon: const Icon(Icons.account_balance_rounded), label: const Text('Banka bilgisini paylaş')),
                ],
              ]))),
              Section(title: 'Borçlar', child: charges.isEmpty
                  ? Card(child: EmptyView(icon: Icons.receipt_long_rounded, title: 'Borç kaydı yok'))
                  : Card(child: Column(children: [for (final c in charges.take(_shown)) ListTile(
                      dense: true,
                      title: Text(c['description'] as String, style: const TextStyle(fontWeight: FontWeight.w600)),
                      // The status sits in the subtitle so large text never squeezes it out of the row.
                      subtitle: Text.rich(TextSpan(children: [
                        TextSpan(text: '${c['debtorName']} · ${period(c['period'] as String)} · son ${date(c['dueDate'] as String)} · '),
                        TextSpan(text: switch (c['status'] as int) { 3 => 'Ödendi', 4 => 'İptal', 2 => 'Kısmen', _ => (c['remainingMinorUnits'] as int) > 0 && daysUntil(c['dueDate'] as String) < 0 ? 'Gecikmiş' : 'Açık' },
                            style: TextStyle(fontWeight: FontWeight.w700, color: c['status'] == 3 ? context.c.success : c['status'] == 4 ? context.c.text3 : context.c.warning)),
                      ])),
                      trailing: MoneyText(money(c['amountMinorUnits'] as int), size: 14)),
                    if (charges.length > _shown) Padding(padding: const EdgeInsets.symmetric(horizontal: 12),
                        child: MoreButton(label: 'Daha fazla göster (${charges.length - _shown} kaldı)', onPressed: () => setState(() => _shown += 60))),
                  ]))),
            ]),
            ListView(padding: const EdgeInsets.all(16), children: [
              if (s.isManager) Padding(padding: const EdgeInsets.only(bottom: 12), child: FilledButton.tonalIcon(
                  onPressed: () async {
                    final hasOwner = people.any((p) => p['role'] == 1 && p['isActive'] == true);
                    if (await showResidentChangeSheet(context, ref, unitId: widget.id, label: name, hasOwner: hasOwner)) setState(() => _v++);
                  },
                  icon: const Icon(Icons.swap_horiz_rounded), label: const Text('Sakin değişikliği'))),
              if (people.isEmpty) Card(child: EmptyView(icon: Icons.person_off_rounded, title: 'Kayıtlı kişi yok')),
              for (final p in people) _Person(p, reminder: reminder,
                  onEnd: s.isManager && p['role'] == 2 && p['isActive'] == true
                      ? () async { if (await endTenancy(context, ref, p)) setState(() => _v++); } : null),
            ]),
            messages.isEmpty
                ? ListView(children: [EmptyView(icon: Icons.outbox_rounded, title: 'Gönderilen mesaj yok', text: 'Hatırlatma, makbuz ve duyurular burada görünür.')])
                : ListView(padding: const EdgeInsets.all(16), children: [Card(child: Column(children: [for (final m in messages) ListTile(
                    dense: true,
                    leading: Icon(switch (m['channel']) { 'sms' => Icons.sms_rounded, 'email' => Icons.mail_rounded, _ => Icons.notifications_rounded }, color: context.c.text3),
                    title: Text(m['title'] as String),
                    subtitle: Text([m['personName'], m['recipient'], ago(m['sentAtUtc'] as String)].where((x) => x != null && '$x'.isNotEmpty).join(' · ')))])),
                    if (moreMessages) MoreButton(label: 'Daha eski mesajlar', busy: _olderBusy, onPressed: () => _moreMessages(messages.length)),
                  ]),
          ]);
        },
      ),
    ));
  }
}

class _Figure extends StatelessWidget {
  const _Figure(this.label, this.value, {this.danger = false});
  final String label, value;
  final bool danger;
  @override
  Widget build(BuildContext context) => Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(label, style: TextStyle(color: context.c.text3, fontSize: 12, fontWeight: FontWeight.w600)),
        FittedBox(fit: BoxFit.scaleDown, child: MoneyText(value, danger: danger, size: 16)),
      ]);
}

class _Person extends StatelessWidget {
  const _Person(this.p, {required this.reminder, this.onEnd});
  final Json p;
  final String reminder;
  /// 18.12.2026: the tenant moved out and nobody moved in (managers only).
  final VoidCallback? onEnd;
  @override
  Widget build(BuildContext context) {
    final links = phoneLinks(p['phoneNumber'] as String?, text: reminder);
    final active = p['isActive'] == true;
    final noContact = p['noContact'] == true;
    return Card(child: Padding(padding: const EdgeInsets.all(14), child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      Row(children: [
        IconTile(p['role'] == 1 ? Icons.key_rounded : Icons.person_rounded, active ? Accent.member(context) : Accent(context.c.text3, context.c.surface2), size: 40),
        const SizedBox(width: 12),
        Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(p['fullName'] as String, style: const TextStyle(fontWeight: FontWeight.w800)),
          Text('${occupancyRole[p['role']] ?? ''} · ${date(p['startDate'] as String)}${p['endDate'] != null ? ' – ${date(p['endDate'] as String)}' : ''}',
              style: TextStyle(color: context.c.text3, fontSize: 13)),
        ])),
        if ((p['openMinorUnits'] as int) > 0) MoneyText(money(p['openMinorUnits'] as int), danger: (p['overdueMinorUnits'] as int) > 0),
      ]),
      if (noContact) Padding(padding: const EdgeInsets.only(top: 8), child: Text('Bu kişiye mesaj gönderilmiyor (kendi isteği).', style: TextStyle(color: context.c.text3, fontSize: 12))),
      if (links != null) Padding(padding: const EdgeInsets.only(top: 10), child: Wrap(spacing: 8, runSpacing: 8, children: [
        OutlinedButton.icon(onPressed: () => launchUrl(links.call), icon: const Icon(Icons.call_rounded), label: const Text('Ara')),
        if (!noContact) OutlinedButton.icon(onPressed: () => launchUrl(links.sms), icon: const Icon(Icons.sms_rounded), label: const Text('SMS')),
        if (!noContact) OutlinedButton.icon(onPressed: () => launchUrl(links.whatsapp, mode: LaunchMode.externalApplication), icon: const Icon(Icons.chat_rounded), label: const Text('WhatsApp')),
      ])),
      if (onEnd != null) Padding(padding: const EdgeInsets.only(top: 10), child: OutlinedButton.icon(onPressed: onEnd,
          icon: const Icon(Icons.logout_rounded), label: const Text('Kiracı çıktı (yeni kiracı yok)'))),
    ])));
  }
}

// ---------------------------------------------------------------- expenses

const expenseCategories = ['Elektrik', 'Su', 'Doğalgaz', 'Temizlik', 'Güvenlik', 'Asansör bakım', 'Bahçe', 'Personel maaş', 'SGK', 'Sigorta',
  'Banka masrafı', 'Tamir-bakım', 'Kırtasiye', 'Diğer'];

class ExpensesScreen extends ConsumerStatefulWidget {
  const ExpensesScreen({super.key});
  @override
  ConsumerState<ExpensesScreen> createState() => _ExpensesState();
}

class _ExpensesState extends ConsumerState<ExpensesScreen> {
  var _period = PeriodRange.thisMonth();
  String? _category;
  bool _noDocument = false;
  int _v = 0;

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final manager = ref.watch(sessionProvider).isManager;
    return Scaffold(
      appBar: AppBar(title: const Text('Giderler')),
      floatingActionButton: manager ? FloatingActionButton.extended(onPressed: _new, icon: const Icon(Icons.add_rounded), label: const Text('Gider ekle')) : null,
      body: Column(children: [
        FilterBar(filters: [
          FilterSpec(label: 'Dönem', icon: Icons.calendar_month_rounded, value: _period.label,
              onTap: () async { final p = await pickPeriod(context, _period); if (p != null) setState(() => _period = p); }),
          FilterSpec(label: 'Kategori', icon: Icons.category_rounded, value: _category,
              onTap: () async { final v = await pickOne(context, 'Kategori', {for (final c in expenseCategories) c: c}, _category); if (v != null) setState(() => _category = v.isEmpty ? null : v); },
              onClear: () => setState(() => _category = null)),
          FilterSpec(label: 'Belge', icon: Icons.description_rounded, value: _noDocument ? 'Belgesiz' : null,
              onTap: () => setState(() => _noDocument = !_noDocument), onClear: () => setState(() => _noDocument = false)),
        ]),
        Expanded(child: Loader<List<dynamic>>(
          key: ValueKey('$_v${_period.fromIso}${_period.toIso}$_category$_noDocument'),
          load: () async => await api.get(api.p('/expenses'), query: {
            'from': _period.fromIso, 'to': _period.toIso,
            if (_category != null) 'category': _category,
            if (_noDocument) 'hasDocument': false,
          }) as List,
          builder: (context, list, reload) {
            final rows = list.cast<Json>();
            final total = rows.where((e) => e['isReversed'] != true).fold<int>(0, (s, e) => s + (e['amountMinorUnits'] as int));
            if (rows.isEmpty) return ListView(children: [EmptyView(icon: Icons.receipt_long_rounded, title: 'Bu dönemde gider yok', accent: Accent.announce(context))]);
            return ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 96), children: [
              Padding(padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 4), child: Row(children: [
                Text('${rows.length} gider', style: TextStyle(color: context.c.text3, fontWeight: FontWeight.w600)), const Spacer(), MoneyText(money(total)),
              ])),
              for (final e in rows) Card(child: ListTile(
                leading: IconTile(e['hasDocument'] == true ? Icons.receipt_rounded : Icons.receipt_long_outlined, Accent.announce(context), size: 40),
                title: Text(e['title'] as String, style: TextStyle(fontWeight: FontWeight.w700, decoration: e['isReversed'] == true ? TextDecoration.lineThrough : null)),
                subtitle: Text([e['category'], date(e['expenseDate'] as String), if (e['vendorName'] != null) e['vendorName'],
                  if (e['hasDocument'] != true) 'Belgesiz', if (e['sharedWithResidents'] == true) 'Sakinlere açık'].join(' · ')),
                trailing: MoneyText(money(e['amountMinorUnits'] as int)),
                onTap: () => _open(e),
              )),
            ]);
          },
        )),
      ]),
    );
  }

  Future<void> _open(Json e) async {
    final api = ref.read(apiProvider);
    List<Json> docs = const [];
    try { docs = ((await api.get(api.p('/expenses/${e['id']}/attachments'))) as List).cast<Json>(); } catch (_) {}
    if (!mounted) return;
    final manager = ref.read(sessionProvider).isManager;
    var shared = e['sharedWithResidents'] == true;
    await showModalBottomSheet(context: context, showDragHandle: true, isScrollControlled: true, builder: (c) => StatefulBuilder(builder: (c, set) => SafeArea(child: ListView(
      shrinkWrap: true, padding: const EdgeInsets.fromLTRB(20, 0, 20, 20), children: [
      Text(e['title'] as String, style: Theme.of(c).textTheme.titleLarge),
      Text('${e['category']} · ${date(e['expenseDate'] as String)} · ${money(e['amountMinorUnits'] as int)}', style: TextStyle(color: c.c.text3)),
      if (e['noDocumentReason'] != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text('Belge yok: ${e['noDocumentReason']}')),
      const SizedBox(height: 8),
      for (final d in docs) ListTile(contentPadding: EdgeInsets.zero,
          leading: Icon((d['contentType'] as String) == 'application/pdf' ? Icons.picture_as_pdf_rounded : Icons.image_rounded),
          title: Text(d['fileName'] as String),
          onTap: () => shareFile(c, () => api.bytes(api.p('/attachments/${d['id']}')), d['fileName'] as String),
          trailing: manager ? IconButton(tooltip: 'Belgeyi sil', icon: Icon(Icons.delete_outline_rounded, color: c.c.danger), onPressed: () async {
            if (!await confirm(c, 'Belge silinsin mi?', '${d['fileName']} kalıcı olarak silinir.', ok: 'Sil', danger: true)) return;
            try {
              await api.delete(api.p('/expenses/${e['id']}/attachments/${d['id']}'));
              set(() => docs = docs.where((x) => x['id'] != d['id']).toList());
              setState(() => _v++);
            } on ApiError catch (x) { if (c.mounted) toast(c, x.message, error: true); }
          }) : const Icon(Icons.ios_share_rounded)),
      // 15.12.2026: bills (fuel, electricity, water…) the manager chooses to show owners and tenants.
      if (manager && docs.isNotEmpty) SwitchListTile(contentPadding: EdgeInsets.zero, value: shared,
          title: const Text('Sakinler görsün'), subtitle: const Text('Malik ve kiracılar “Site faturaları”nda açar'),
          onChanged: (v) async {
            try {
              await api.put(api.p('/expenses/${e['id']}/share'), {'share': v});
              set(() => shared = v);
              setState(() => _v++);
            } on ApiError catch (x) { if (c.mounted) toast(c, x.message, error: true); }
          }),
      if (manager && docs.length < 5) OutlinedButton.icon(onPressed: () async { Navigator.pop(c); await _attach(e['id'] as String); },
          icon: const Icon(Icons.attach_file_rounded), label: const Text('Fiş / fatura ekle (fotoğraf ya da PDF)')),
    ]))));
  }

  Future<bool> _attach(String id) async {
    final doc = await pickDocument(context, title: 'Fiş / fatura ekle', maxBytes: 10 * 1024 * 1024);
    if (doc == null) return false;
    final api = ref.read(apiProvider);
    try {
      await api.upload(api.p('/expenses/$id/attachments'), 'file', doc.bytes, doc.name);
      if (mounted) { toast(context, 'Belge eklendi.'); setState(() => _v++); }
      return true;
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
      return false;
    }
  }

  Future<void> _new() async {
    final api = ref.read(apiProvider);
    List<Json> accounts = const [];
    try { accounts = ((await api.get(api.p('/accounts'))) as List).cast<Json>().where((a) => a['isActive'] == true).toList(); } catch (_) {}
    if (!mounted) return;
    final title = TextEditingController(), vendor = TextEditingController(), amount = TextEditingController(), reason = TextEditingController();
    var category = expenseCategories.first;
    String? account = accounts.firstOrNull?['id'] as String?;
    var day = DateTime.now();
    PickedDocument? photo;
    var share = false;
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Gider ekle', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        DropdownButtonFormField<String>(initialValue: category, decoration: const InputDecoration(labelText: 'Kategori'),
            items: [for (final k in expenseCategories) DropdownMenuItem(value: k, child: Text(k))], onChanged: (v) => category = v ?? category),
        const SizedBox(height: 10),
        TextField(controller: title, textCapitalization: TextCapitalization.sentences, decoration: const InputDecoration(labelText: 'Açıklama', hintText: 'Ör. Kasım elektrik faturası')),
        const SizedBox(height: 10),
        TextField(controller: amount, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Tutar (₺)')),
        const SizedBox(height: 10),
        TextField(controller: vendor, decoration: const InputDecoration(labelText: 'Firma (isteğe bağlı)')),
        const SizedBox(height: 10),
        if (accounts.length > 1) ...[
          DropdownButtonFormField<String>(initialValue: account, decoration: const InputDecoration(labelText: 'Ödendiği hesap'),
              items: [for (final a in accounts) DropdownMenuItem(value: a['id'] as String, child: Text(a['name'] as String))], onChanged: (v) => account = v),
          const SizedBox(height: 10),
        ],
        ListTile(contentPadding: EdgeInsets.zero, leading: const Icon(Icons.event_rounded), title: Text('Tarih: ${day.day.toString().padLeft(2, '0')}.${day.month.toString().padLeft(2, '0')}.${day.year}'),
            onTap: () async { final d = await showDatePicker(context: c, initialDate: day, firstDate: DateTime(2020), lastDate: DateTime.now(), locale: const Locale('tr', 'TR')); if (d != null) set(() => day = d); }),
        OutlinedButton.icon(onPressed: () async { final f = await pickDocument(c, title: 'Fiş / fatura ekle', maxBytes: 10 * 1024 * 1024); if (f != null) set(() => photo = f); },
            icon: Icon(photo == null ? Icons.attach_file_rounded : Icons.check_circle_rounded),
            label: Text(photo == null ? 'Fiş / fatura ekle (fotoğraf ya da PDF)' : 'Eklendi: ${photo!.name}')),
        if (photo != null) SwitchListTile(contentPadding: EdgeInsets.zero, value: share, onChanged: (v) => set(() => share = v),
            title: const Text('Sakinler görsün'), subtitle: const Text('Yakıt, elektrik, su gibi faturalar için')),
        if (photo == null) ...[
          const SizedBox(height: 8),
          TextField(controller: reason, decoration: const InputDecoration(labelText: 'Belge yoksa nedeni', hintText: 'Ör. Fatura e-postayla gelecek')),
        ],
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Kaydet')),
      ])))));
    final minor = parseMoney(amount.text);
    if (ok != true) return;
    if (minor == null || minor == 0 || title.text.trim().isEmpty || account == null) { if (mounted) toast(context, 'Açıklama, tutar ve hesap gerekli.', error: true); return; }
    try {
      final e = await api.post(api.p('/expenses'), {'financialAccountId': account, 'category': category, 'title': title.text.trim(),
        'vendorName': vendor.text.trim().isEmpty ? null : vendor.text.trim(), 'amountMinorUnits': minor,
        'expenseDate': '${day.year}-${day.month.toString().padLeft(2, '0')}-${day.day.toString().padLeft(2, '0')}',
        'hasDocument': false, 'noDocumentReason': photo == null ? (reason.text.trim().isEmpty ? null : reason.text.trim()) : null}) as Json;
      if (photo != null) {
        try {
          await api.upload(api.p('/expenses/${e['id']}/attachments'), 'file', photo!.bytes, photo!.name);
          if (share) await api.put(api.p('/expenses/${e['id']}/share'), {'share': true});
        } on ApiError catch (x) { if (mounted) toast(context, 'Gider kaydedildi; belge eklenemedi: ${x.message}', error: true); }
      }
      if (mounted) { toast(context, 'Gider kaydedildi.'); setState(() => _v++); }
    } on ApiError catch (x) {
      if (mounted) toast(context, x.message, error: true);
    }
  }
}
