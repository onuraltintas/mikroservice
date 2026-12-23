import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

/// 15.12.2026 (mobil Faz 4): every report with a period filter, read on the phone and shared as Excel or PDF.

/// One report: its screen title, a hint, its Excel kind (the server's /reports/{kind}/xlsx) and whether it takes a year instead of a period.
class ReportKind {
  const ReportKind(this.id, this.title, this.hint, this.icon, {this.excel, this.yearOnly = false, this.noPeriod = false});
  final String id, title, hint;
  final IconData icon;
  final String? excel;
  final bool yearOnly, noPeriod;
}

const reportKinds = [
  ReportKind('gelir-gider', 'Gelir-gider', 'Tahakkuk, tahsilat, gider ve kasa', Icons.account_balance_wallet_rounded, excel: 'gelir-gider'),
  // 23.12.2026: for the board and the general assembly.
  ReportKind('kurul', 'Kurul raporu', 'Türe göre gelir, ay ay gider, kasa; imza alanlı PDF', Icons.groups_rounded, excel: 'kurul'),
  ReportKind('mizan', 'Daire mizanı', 'Her dairenin devreden, borç, alacak, bakiye', Icons.table_rows_rounded, excel: 'mizan'),
  ReportKind('yaslandirma', 'Borç yaşlandırma', 'Kim ne zamandır borçlu', Icons.hourglass_bottom_rounded, excel: 'yaslandirma', noPeriod: true),
  ReportKind('butce', 'Bütçe ve gerçekleşen', 'Yıllık plan ile yapılanlar', Icons.savings_rounded, excel: 'butce', yearOnly: true),
  ReportKind('giderler', 'Gider dökümü', 'Belgeli ve belgesiz giderler', Icons.receipt_long_rounded, excel: 'giderler'),
  ReportKind('hareketler', 'Hesap hareketleri', 'Borç, tahsilat ve giderlerin tümü', Icons.swap_vert_rounded),
  ReportKind('iptaller', 'İptal ve düzeltmeler', 'Ters kayıtlar', Icons.undo_rounded),
  ReportKind('denetim', 'Denetim raporu (PDF)', 'Denetim kurulu için dönem raporu', Icons.picture_as_pdf_rounded),
];

/// The query a report sends for a period (a year report sends the year).
Map<String, dynamic> reportQuery(ReportKind k, PeriodRange p) =>
    k.noPeriod ? const {} : k.yearOnly ? {'year': p.from.year} : {'from': p.fromIso, 'to': p.toIso};

class ReportsScreen extends ConsumerWidget {
  const ReportsScreen({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Raporlar')),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        Card(child: Column(children: [for (final k in reportKinds) ListTile(
          leading: IconTile(k.icon, Accent.report(context), size: 40),
          title: Text(k.title, style: const TextStyle(fontWeight: FontWeight.w700)),
          subtitle: Text(k.hint),
          trailing: const Icon(Icons.chevron_right_rounded),
          onTap: () => context.push('/raporlar/${k.id}'),
        )])),
        const SizedBox(height: 12),
        OutlinedButton.icon(
          onPressed: () => shareFile(context, () => api.bytes(api.p('/reports/finance-summary/pdf')), 'finans-ozeti.pdf'),
          icon: const Icon(Icons.summarize_rounded), label: const Text('Yılın finans özeti (PDF)')),
      ]),
    );
  }
}

class ReportScreen extends ConsumerStatefulWidget {
  const ReportScreen({super.key, required this.kind});
  final String kind;
  @override
  ConsumerState<ReportScreen> createState() => _ReportState();
}

class _ReportState extends ConsumerState<ReportScreen> {
  late final ReportKind _k = reportKinds.firstWhere((k) => k.id == widget.kind, orElse: () => reportKinds.first);
  late var _period = _k.yearOnly ? PeriodRange.thisYear() : PeriodRange.thisMonth();
  int? _entryType;
  String _q = '';
  /// 18.12.2026: the ledger's count and total over every matching row (the list loads 50 at a time).
  int _count = 0, _total = 0;

  String get _base => switch (_k.id) {
        'gelir-gider' => '/reports/income-expense',
        'mizan' => '/reports/trial-balance',
        'yaslandirma' => '/reports/unit-balances',
        'butce' => '/reports/budget-actual',
        'giderler' => '/reports/expenses',
        'hareketler' => '/reports/ledger',
        'iptaller' => '/reports/reversals',
        _ => '',
      };

  Map<String, dynamic> get _query => {
        ...reportQuery(_k, _period),
        if (_k.id == 'hareketler') ...{if (_entryType != null) 'entryType': _entryType, if (_q.isNotEmpty) 'q': _q},
      };

  Future<void> _excel() {
    final api = ref.read(apiProvider);
    final name = '${_k.id}-${_period.fromIso}.xlsx';
    if (_k.id == 'hareketler') return shareFile(context, () => api.bytes(api.p('/reports/ledger/xlsx'), query: _query), name);
    return shareFile(context, () => api.bytes(api.p('/reports/${_k.excel}/xlsx'), query: {'from': _period.fromIso, 'to': _period.toIso}), name);
  }

  Future<void> _pdf() {
    final api = ref.read(apiProvider);
    final board = _k.id == 'kurul';
    return shareFile(context, () => api.bytes(api.p(board ? '/reports/board/pdf' : '/reports/audit/pdf'), query: {'from': _period.fromIso, 'to': _period.toIso}),
        '${board ? 'gelir-gider-raporu' : 'denetim-raporu'}-${_period.fromIso}.pdf');
  }

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final canExcel = _k.excel != null || _k.id == 'hareketler';
    return Scaffold(
      appBar: AppBar(title: Text(_k.title), actions: [
        if (canExcel) IconButton(tooltip: 'Excel olarak paylaş', icon: const Icon(Icons.grid_on_rounded), onPressed: _excel),
        if (_k.id == 'gelir-gider' || _k.id == 'denetim' || _k.id == 'kurul') IconButton(tooltip: 'PDF olarak paylaş', icon: const Icon(Icons.picture_as_pdf_rounded), onPressed: _pdf),
      ]),
      body: Column(children: [
        if (!_k.noPeriod) FilterBar(
          search: _k.id == 'hareketler' ? _q : null,
          onSearch: _k.id == 'hareketler' ? (v) => setState(() => _q = v) : null,
          filters: [
            FilterSpec(label: _k.yearOnly ? 'Yıl' : 'Dönem', icon: Icons.calendar_month_rounded, value: _k.yearOnly ? '${_period.from.year}' : _period.label,
                onTap: () async {
                  if (_k.yearOnly) {
                    final y = DateTime.now().year;
                    final v = await pickOne(context, 'Yıl', {for (var i = 0; i < 5; i++) '${y - i}': '${y - i}'}, '${_period.from.year}');
                    if (v != null && v.isNotEmpty) setState(() => _period = PeriodRange.year(int.parse(v)));
                  } else {
                    final p = await pickPeriod(context, _period);
                    if (p != null) setState(() => _period = p);
                  }
                }),
            if (_k.id == 'hareketler') FilterSpec(label: 'Tür', icon: Icons.category_rounded, value: _entryTypes[_entryType],
                onTap: () async { final v = await pickOne(context, 'Tür', {for (final e in _entryTypes.entries) '${e.key}': e.value}, _entryType?.toString()); if (v != null) setState(() => _entryType = v.isEmpty ? null : int.parse(v)); },
                onClear: () => setState(() => _entryType = null)),
          ]),
        Expanded(child: _k.id == 'kurul'
            ? ListView(padding: const EdgeInsets.all(16), children: [
                Card(child: EmptyView(icon: Icons.groups_rounded, title: 'Kurul raporu', text: '${_period.label} için borç türüne göre gelir (tahakkuk ve tahsilat), kategoriye ve aya göre gider, kasa ve banka; imza alanlı.', accent: Accent.report(context))),
                const SizedBox(height: 12),
                FilledButton.icon(onPressed: _pdf, icon: const Icon(Icons.picture_as_pdf_rounded), label: const Text('PDF’i hazırla ve paylaş')),
                const SizedBox(height: 8),
                OutlinedButton.icon(onPressed: _excel, icon: const Icon(Icons.grid_on_rounded), label: const Text('Excel olarak paylaş')),
              ])
            : _k.id == 'denetim'
            ? ListView(padding: const EdgeInsets.all(16), children: [
                Card(child: EmptyView(icon: Icons.picture_as_pdf_rounded, title: 'Denetim raporu', text: '${_period.label} için gelir-gider, mizan, giderler ve iptaller tek PDF’te.', accent: Accent.report(context))),
                const SizedBox(height: 12),
                FilledButton.icon(onPressed: _pdf, icon: const Icon(Icons.ios_share_rounded), label: const Text('PDF’i hazırla ve paylaş')),
              ])
            : _k.id == 'hareketler'
            ? PagedLoader(
                key: ValueKey('${_k.id}$_query'),
                load: (skip, take) async {
                  final r = await api.get(api.p('/reports/ledger/page'), query: {..._query, 'skip': skip, 'take': take}) as Json;
                  _count = r['totalCount'] as int; _total = r['totalMinorUnits'] as int;
                  return r['items'] as List;
                },
                builder: (context, rows, more, _) => _ledger(context, rows.cast<Json>(), more),
              )
            : Loader<dynamic>(
                key: ValueKey('${_k.id}$_query'),
                load: () => api.get(api.p(_base), query: _query),
                builder: (context, data, reload) => RefreshIndicator(onRefresh: reload, child: _body(context, data)),
              )),
      ]),
    );
  }

  static const _entryTypes = {1: 'Borç', 2: 'Gecikme faizi', 3: 'Tahsilat', 4: 'Gider', 5: 'Ters kayıt'};

  /// Every matching row page by page; the search also finds a receipt number or a flat ("G-7").
  Widget _ledger(BuildContext context, List<Json> rows, Widget? more) {
    if (rows.isEmpty) return ListView(children: [EmptyView(icon: Icons.inbox_rounded, title: 'Bu dönemde kayıt yok', accent: Accent.report(context))]);
    return ListView(padding: const EdgeInsets.all(16), children: [
      Card(child: ListTile(
        title: Text('$_count kayıt', style: const TextStyle(fontWeight: FontWeight.w800)),
        subtitle: Text(_entryType == null ? 'Toplam için bir tür seçin' : '${_entryTypes[_entryType]} toplamı (iptaller hariç)'),
        trailing: _entryType == null ? null : MoneyText(money(_total), size: 16))),
      const SizedBox(height: 8),
      Card(child: Column(children: [for (final x in rows) ListTile(
        dense: true, title: Text(x['description'] as String, style: const TextStyle(fontWeight: FontWeight.w600)),
        subtitle: Text([_entryTypes[x['entryType']], date(x['entryDate'] as String), if (x['blockName'] != null) '${x['blockName']} / ${x['unitNumber']}',
          if (x['receiptNumber'] != null) 'Makbuz ${x['receiptNumber']}', if (x['isReversed'] == true) 'ters kayıtla kapandı'].join(' · ')),
        trailing: MoneyText(money(x['amountMinorUnits'] as int), size: 14))])),
      if (more != null) more,
    ]);
  }

  Widget _body(BuildContext context, dynamic data) {
    Widget line(String label, int amount, {String? sub, bool danger = false, bool bold = false}) => ListTile(
          dense: true, title: Text(label, style: TextStyle(fontWeight: bold ? FontWeight.w800 : FontWeight.w600)),
          subtitle: sub == null ? null : Text(sub), trailing: MoneyText(money(amount), danger: danger, size: bold ? 16 : 14));
    Widget empty() => ListView(children: [EmptyView(icon: Icons.inbox_rounded, title: 'Bu dönemde kayıt yok', accent: Accent.report(context))]);
    switch (_k.id) {
      case 'gelir-gider':
        final r = data as Json;
        List<Json> l(String k) => (r[k] as List).cast<Json>();
        return ListView(padding: const EdgeInsets.all(16), children: [
          Row(children: [
            Expanded(child: StatCard(label: 'Tahsilat', value: money(r['totalCollectedMinorUnits'] as int), icon: Icons.south_west_rounded, accent: Accent.payment(context), valueColor: context.c.success)),
            const SizedBox(width: 8),
            Expanded(child: StatCard(label: 'Gider', value: money(r['totalExpenseMinorUnits'] as int), icon: Icons.north_east_rounded, accent: Accent.ticket(context), valueColor: context.c.danger)),
          ]),
          const SizedBox(height: 8),
          StatCard(label: 'Net nakit', value: money(r['netCashMinorUnits'] as int), icon: Icons.account_balance_rounded, accent: Accent.finance(context)),
          Section(title: 'Tahakkuk', child: Card(child: Column(children: [for (final x in l('accrued')) line(x['label'] as String, x['amountMinorUnits'] as int, sub: '${x['count']} kayıt'),
            line('Toplam', r['totalAccruedMinorUnits'] as int, bold: true)]))),
          Section(title: 'Tahsilat', child: Card(child: Column(children: [for (final x in l('collected')) line(x['label'] as String, x['amountMinorUnits'] as int, sub: '${x['count']} kayıt')]))),
          Section(title: 'Gider', child: Card(child: Column(children: [for (final x in l('expenses')) line(x['label'] as String, x['amountMinorUnits'] as int, sub: '${x['count']} kayıt')]))),
          Section(title: 'Kasa ve banka', child: Card(child: Column(children: [for (final a in l('accounts')) line(a['name'] as String, a['closingMinorUnits'] as int,
              sub: 'Devreden ${money(a['openingMinorUnits'] as int)} · giriş ${money(a['inMinorUnits'] as int)} · çıkış ${money(a['outMinorUnits'] as int)}')]))),
        ]);
      case 'mizan':
        final r = data as Json;
        final rows = (r['rows'] as List).cast<Json>();
        if (rows.isEmpty) return empty();
        return ListView(padding: const EdgeInsets.all(16), children: [
          Card(child: Column(children: [
            line('Devreden', r['openingMinorUnits'] as int), line('Borç', r['debitMinorUnits'] as int), line('Alacak', r['creditMinorUnits'] as int),
            line('Bakiye', r['closingMinorUnits'] as int, bold: true, danger: (r['closingMinorUnits'] as int) > 0),
          ])),
          const SizedBox(height: 8),
          Card(child: Column(children: [for (final x in rows) line('${x['blockName']} / ${x['unitNumber']}', x['closingMinorUnits'] as int,
              sub: '${x['residents'] ?? 'Boş'} · borç ${money(x['debitMinorUnits'] as int)} · alacak ${money(x['creditMinorUnits'] as int)}', danger: (x['closingMinorUnits'] as int) > 0)])),
        ]);
      case 'yaslandirma':
        final rows = (data as List).cast<Json>().where((x) => (x['balanceMinorUnits'] as int) > 0).toList()
          ..sort((a, b) => (b['maxOverdueDays'] as int).compareTo(a['maxOverdueDays'] as int));
        if (rows.isEmpty) return empty();
        final buckets = <String, int>{};
        for (final x in rows) { buckets[x['agingBucket'] as String] = (buckets[x['agingBucket'] as String] ?? 0) + (x['balanceMinorUnits'] as int); }
        return ListView(padding: const EdgeInsets.all(16), children: [
          Card(child: Column(children: [for (final e in buckets.entries) line(e.key, e.value, danger: e.key != 'Güncel')])),
          const SizedBox(height: 8),
          Card(child: Column(children: [for (final x in rows) ListTile(dense: true,
              title: Text('${x['blockName']} / ${x['unitNumber']}', style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text('${x['primaryResidentName'] ?? 'Boş'} · ${x['agingBucket']}'),
              trailing: MoneyText(money(x['balanceMinorUnits'] as int), danger: (x['maxOverdueDays'] as int) > 0),
              onTap: () => context.push('/daire/${x['unitId']}'))])),
        ]);
      case 'butce':
        final r = data as Json;
        final lines = (r['lines'] as List).cast<Json>();
        if (lines.isEmpty) return ListView(children: [EmptyView(icon: Icons.savings_rounded, title: 'Bu yıl için bütçe girilmemiş', text: 'Bütçe web panelde Raporlar’dan girilir.', accent: Accent.report(context))]);
        Widget part(int kind, String title) => Section(title: title, child: Card(child: Column(children: [for (final x in lines.where((l) => l['kind'] == kind)) ListTile(dense: true,
            title: Text(x['label'] as String, style: const TextStyle(fontWeight: FontWeight.w600)),
            subtitle: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('Plan ${money(x['plannedMinorUnits'] as int)} · gerçekleşen ${money(x['actualMinorUnits'] as int)}'),
              const SizedBox(height: 4),
              LinearProgressIndicator(value: (((x['realizedPercent'] as num?) ?? 0) / 100).clamp(0, 1).toDouble(), minHeight: 6, borderRadius: BorderRadius.circular(3)),
            ]),
            trailing: Text(x['realizedPercent'] == null ? '—' : '%${(x['realizedPercent'] as num).round()}', style: const TextStyle(fontWeight: FontWeight.w800)))])));
        return ListView(padding: const EdgeInsets.all(16), children: [part(1, 'Gelir'), part(2, 'Gider')]);
      case 'giderler':
        final rows = (data as List).cast<Json>();
        if (rows.isEmpty) return empty();
        final total = rows.where((x) => x['reversed'] != true).fold<int>(0, (s, x) => s + (x['amountMinorUnits'] as int));
        final missing = rows.where((x) => x['hasDocument'] != true && x['reversed'] != true).length;
        return ListView(padding: const EdgeInsets.all(16), children: [
          Card(child: Column(children: [line('Toplam', total, bold: true), if (missing > 0) ListTile(dense: true, leading: Icon(Icons.warning_amber_rounded, color: context.c.warning), title: Text('$missing gider belgesiz'))])),
          const SizedBox(height: 8),
          Card(child: Column(children: [for (final x in rows) line(x['title'] as String, x['amountMinorUnits'] as int,
              sub: '${x['category']} · ${date(x['date'] as String)}${x['hasDocument'] == true ? '' : ' · belgesiz'}${x['reversed'] == true ? ' · iptal' : ''}')])),
        ]);
      case 'iptaller':
        final rows = (data as List).cast<Json>();
        if (rows.isEmpty) return empty();
        return ListView(padding: const EdgeInsets.all(16), children: [Card(child: Column(children: [for (final x in rows) line(x['description'] as String, x['amountMinorUnits'] as int,
            sub: [x['kind'], date(x['date'] as String), x['unitLabel']].where((e) => e != null).join(' · '))]))]);
    }
    return empty();
  }
}
