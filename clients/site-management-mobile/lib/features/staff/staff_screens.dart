import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:intl/intl.dart';
import 'package:share_plus/share_plus.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

/// 15.12.2026 (mobil Faz 5): the gate (visitors, parcels), bookings and the maintenance plan.

final _time = DateFormat('dd.MM HH:mm', 'tr_TR');
String localTime(String iso) => _time.format(DateTime.parse(iso).toLocal());

const visitorStatus = {1: 'Bekleniyor', 2: 'Geldi', 3: 'Süresi doldu', 4: 'İptal'};
const carriers = ['Yurtiçi', 'Aras', 'MNG', 'PTT', 'Trendyol Express', 'HepsiJet', 'Sürat', 'UPS', 'DHL', 'Diğer'];

/// The flats a user can pick: a resident their own, the gate every flat.
Future<List<Json>> pickableUnits(Api api, SessionState s) async {
  if (s.isStaff || s.isBoard) {
    final st = await api.get(api.p('/structure')) as Json;
    return [for (final b in (st['blocks'] as List).cast<Json>()) ...(b['units'] as List).cast<Json>().map((u) => {'unitId': u['id'], 'label': '${u['blockName']} / ${u['unitNumber']}'})];
  }
  final info = await api.get(api.p('/payment-info')) as Json;
  return [for (final u in (info['units'] as List).cast<Json>()) {'unitId': u['unitId'], 'label': '${u['blockName']} / ${u['unitNumber']}'}];
}

Future<String?> pickUnit(BuildContext context, List<Json> units) async {
  if (units.length == 1) return units.first['unitId'] as String;
  final v = await pickOne(context, 'Daire', {for (final u in units) u['unitId'] as String: u['label'] as String}, null);
  return v == null || v.isEmpty ? null : v;
}

// ---------------------------------------------------------------- visitors

class VisitorsScreen extends ConsumerStatefulWidget {
  const VisitorsScreen({super.key});
  @override
  ConsumerState<VisitorsScreen> createState() => _VisitorsState();
}

class _VisitorsState extends ConsumerState<VisitorsScreen> {
  int _v = 0;
  final _code = TextEditingController();

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final s = ref.watch(sessionProvider);
    final gate = s.isStaff || s.isManager;
    return Scaffold(
      appBar: AppBar(title: const Text('Ziyaretçiler')),
      floatingActionButton: s.isResident ? FloatingActionButton.extended(onPressed: _invite, icon: const Icon(Icons.person_add_alt_rounded), label: const Text('Ziyaretçi davet et')) : null,
      // 18.12.2026: page by page (the list stopped at 200).
      body: PagedLoader(
        key: ValueKey(_v),
        load: (skip, take) async => await api.get(api.p('/visitors/passes'), query: {'skip': skip, 'take': take}) as List,
        builder: (context, list, more, reload) {
          final passes = list.cast<Json>();
          return ListView(padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [
            if (gate) Card(child: Padding(padding: const EdgeInsets.all(12), child: Row(children: [
              Expanded(child: TextField(controller: _code, textCapitalization: TextCapitalization.characters,
                  decoration: const InputDecoration(labelText: 'Davet kodu', hintText: 'Ziyaretçinin gösterdiği kod'))),
              const SizedBox(width: 8),
              FilledButton(onPressed: () => _checkIn(code: _code.text), child: const Text('İçeri al')),
            ]))),
            if (passes.isEmpty) EmptyView(icon: Icons.badge_rounded, title: gate ? 'Bugün beklenen ziyaretçi yok' : 'Davetiniz yok',
                text: gate ? null : 'Gelecek misafiriniz için davet oluşturun; güvenlik adını ve kodunu görür.', accent: Accent.member(context)),
            for (final p in passes) Card(child: ListTile(
              leading: IconTile(p['status'] == 2 ? Icons.how_to_reg_rounded : Icons.badge_rounded, p['status'] == 1 ? Accent.member(context) : Accent(context.c.text3, context.c.surface2), size: 40),
              title: Text(p['visitorName'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text([p['unit'], if (p['vehiclePlate'] != null) p['vehiclePlate'], '${localTime(p['validFromUtc'] as String)} – ${localTime(p['validUntilUtc'] as String)}',
                if (!gate && p['status'] == 1) 'Kod ${p['qrToken']}'].join(' · ')),
              trailing: p['status'] == 1
                  ? (gate ? FilledButton.tonal(onPressed: () => _checkIn(id: p['id'] as String), child: const Text('Geldi'))
                      : IconButton(tooltip: 'Davet kodunu paylaş', icon: const Icon(Icons.ios_share_rounded), onPressed: () => _share(p)))
                  : Pill(visitorStatus[p['status']] ?? ''),
              onLongPress: !gate && p['status'] == 1 ? () => _revoke(p) : null,
            )),
            if (more != null) more,
          ]);
        },
      ),
    );
  }

  Future<void> _checkIn({String? id, String? code}) async {
    final api = ref.read(apiProvider);
    try {
      final r = id != null
          ? await api.post(api.p('/visitors/passes/$id/check-in')) as Json
          : await api.post(api.p('/visitors/check-in'), {'qrToken': (code ?? '').trim()}) as Json;
      _code.clear();
      if (mounted) { toast(context, '${(r['pass'] as Json?)?['visitorName'] ?? 'Ziyaretçi'} içeri alındı; daireye bildirim gitti.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  void _share(Json p) => Share.share('${ref.read(sessionProvider).site?.name ?? 'Site'} girişinde güvenliğe bu kodu söyleyin: ${p['qrToken']} '
      '(${localTime(p['validFromUtc'] as String)} – ${localTime(p['validUntilUtc'] as String)})');

  Future<void> _revoke(Json p) async {
    if (!await confirm(context, 'Davet iptal edilsin mi?', '${p['visitorName']} bu kodla giremez.', ok: 'İptal et', danger: true)) return;
    final api = ref.read(apiProvider);
    try { await api.post(api.p('/visitors/passes/${p['id']}/revoke')); if (mounted) setState(() => _v++); }
    on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }

  Future<void> _invite() async {
    final api = ref.read(apiProvider);
    List<Json> units = const [];
    try { units = await pickableUnits(api, ref.read(sessionProvider)); } catch (_) {}
    if (!mounted || units.isEmpty) return;
    final unit = await pickUnit(context, units);
    if (unit == null || !mounted) return;
    final name = TextEditingController(), plate = TextEditingController();
    var day = DateTime.now();
    var hours = 4;
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Ziyaretçi davet et', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        TextField(controller: name, textCapitalization: TextCapitalization.words, decoration: const InputDecoration(labelText: 'Ziyaretçinin adı')),
        const SizedBox(height: 10),
        TextField(controller: plate, textCapitalization: TextCapitalization.characters, decoration: const InputDecoration(labelText: 'Araç plakası (isteğe bağlı)')),
        const SizedBox(height: 10),
        OutlinedButton.icon(icon: const Icon(Icons.schedule_rounded), label: Text('Geliş: ${_time.format(day)}'), onPressed: () async {
          final d = await showDatePicker(context: c, initialDate: day, firstDate: DateTime.now().subtract(const Duration(days: 1)), lastDate: DateTime.now().add(const Duration(days: 60)), locale: const Locale('tr', 'TR'));
          if (d == null || !c.mounted) return;
          final t = await showTimePicker(context: c, initialTime: TimeOfDay.fromDateTime(day));
          set(() => day = DateTime(d.year, d.month, d.day, t?.hour ?? day.hour, t?.minute ?? day.minute));
        }),
        const SizedBox(height: 10),
        Wrap(spacing: 8, children: [for (final h in const [2, 4, 8, 24]) ChoiceChip(label: Text('$h saat geçerli'), selected: hours == h, onSelected: (_) => set(() => hours = h))]),
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Davet oluştur')),
      ]))));
    if (ok != true || name.text.trim().isEmpty) return;
    try {
      final from = day.subtract(const Duration(minutes: 30));
      final p = await api.post(api.p('/visitors/passes'), {'unitId': unit, 'visitorName': name.text.trim(),
        'vehiclePlate': plate.text.trim().isEmpty ? null : plate.text.trim().toUpperCase(),
        'validFromUtc': from.toUtc().toIso8601String(), 'validUntilUtc': day.add(Duration(hours: hours)).toUtc().toIso8601String()}) as Json;
      if (!mounted) return;
      setState(() => _v++);
      await showDialog(context: context, builder: (c) => AlertDialog(
        title: const Text('Davet hazır'),
        content: Column(mainAxisSize: MainAxisSize.min, children: [
          const Text('Ziyaretçiniz girişte bu kodu söyler:'),
          const SizedBox(height: 12),
          SelectableText(p['qrToken'] as String, style: TextStyle(fontSize: 30, fontWeight: FontWeight.w900, letterSpacing: 3, color: c.c.brandStrong)),
        ]),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c), child: const Text('Kapat')),
          FilledButton.icon(onPressed: () { Navigator.pop(c); _share(p); }, icon: const Icon(Icons.ios_share_rounded), label: const Text('Paylaş')),
        ]));
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

// ---------------------------------------------------------------- parcels

class ParcelsScreen extends ConsumerStatefulWidget {
  const ParcelsScreen({super.key});
  @override
  ConsumerState<ParcelsScreen> createState() => _ParcelsState();
}

class _ParcelsState extends ConsumerState<ParcelsScreen> {
  int _v = 0;
  bool _waiting = true;

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final s = ref.watch(sessionProvider);
    final gate = s.isStaff || s.isManager;
    return Scaffold(
      appBar: AppBar(title: const Text('Kargolar')),
      floatingActionButton: gate ? FloatingActionButton.extended(onPressed: _register, icon: const Icon(Icons.add_box_rounded), label: const Text('Kargo kaydet')) : null,
      body: Column(children: [
        Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 0), child: Align(alignment: Alignment.centerLeft, child: SegmentedButton<bool>(
          segments: const [ButtonSegment(value: true, label: Text('Bekleyen')), ButtonSegment(value: false, label: Text('Tümü'))],
          selected: {_waiting}, showSelectedIcon: false, onSelectionChanged: (v) => setState(() => _waiting = v.first)))),
        Expanded(child: PagedLoader(
          key: ValueKey('$_v$_waiting'),
          load: (skip, take) async => await api.get(api.p('/parcels'), query: {if (_waiting) 'status': 1, 'skip': skip, 'take': take}) as List,
          builder: (context, list, more, reload) {
            final parcels = list.cast<Json>();
            if (parcels.isEmpty) return ListView(children: [EmptyView(icon: Icons.inventory_2_rounded, title: _waiting ? 'Bekleyen kargo yok' : 'Kargo kaydı yok', accent: Accent.notice(context))]);
            return ListView(padding: const EdgeInsets.fromLTRB(16, 12, 16, 96), children: [for (final p in parcels) Card(child: ListTile(
              leading: IconTile(p['status'] == 1 ? Icons.inventory_2_rounded : Icons.task_alt_rounded, p['status'] == 1 ? Accent.notice(context) : Accent(context.c.text3, context.c.surface2), size: 40),
              title: Text('${p['unit']} · ${p['carrierName']}', style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text([if (p['trackingCode'] != null) p['trackingCode'], 'Geldi ${localTime(p['receivedAtUtc'] as String)}',
                if (p['deliveredAtUtc'] != null) 'teslim ${localTime(p['deliveredAtUtc'] as String)}'].join(' · ')),
              trailing: p['status'] == 1 ? (gate ? FilledButton.tonal(onPressed: () => _deliver(p), child: const Text('Teslim et')) : const Pill('Güvenlikte')) : const Pill('Teslim edildi'),
            )), if (more != null) more]);
          },
        )),
      ]),
    );
  }

  Future<void> _deliver(Json p) async {
    final api = ref.read(apiProvider);
    try { await api.post(api.p('/parcels/${p['id']}/deliver')); if (mounted) { toast(context, 'Teslim edildi.'); setState(() => _v++); } }
    on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }

  Future<void> _register() async {
    final api = ref.read(apiProvider);
    List<Json> units = const [];
    try { units = await pickableUnits(api, ref.read(sessionProvider)); } catch (_) {}
    if (!mounted || units.isEmpty) return;
    final unit = await pickUnit(context, units);
    if (unit == null || !mounted) return;
    var carrier = carriers.first;
    final code = TextEditingController();
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Kargo · ${units.firstWhere((u) => u['unitId'] == unit)['label']}', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        Wrap(spacing: 8, runSpacing: 8, children: [for (final k in carriers) ChoiceChip(label: Text(k), selected: carrier == k, onSelected: (_) => set(() => carrier = k))]),
        const SizedBox(height: 10),
        TextField(controller: code, decoration: const InputDecoration(labelText: 'Takip no (isteğe bağlı)')),
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Kaydet ve daireye haber ver')),
      ]))));
    if (ok != true) return;
    try {
      await api.post(api.p('/parcels'), {'unitId': unit, 'carrierName': carrier, 'trackingCode': code.text.trim().isEmpty ? null : code.text.trim()});
      if (mounted) { toast(context, 'Kaydedildi; daireye bildirim gitti.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

// ---------------------------------------------------------------- bookings

class ReservationsScreen extends ConsumerStatefulWidget {
  const ReservationsScreen({super.key});
  @override
  ConsumerState<ReservationsScreen> createState() => _ReservationsState();
}

class _ReservationsState extends ConsumerState<ReservationsScreen> {
  String? _facility;
  int _v = 0;

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final s = ref.watch(sessionProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Rezervasyonlar'), actions: [
        if (s.isManager) IconButton(tooltip: 'Tesis ekle', icon: const Icon(Icons.add_business_rounded), onPressed: _addFacility),
      ]),
      floatingActionButton: s.isResident ? FloatingActionButton.extended(onPressed: _book, icon: const Icon(Icons.event_available_rounded), label: const Text('Rezervasyon yap')) : null,
      body: Loader<List<dynamic>>(
        key: ValueKey('$_v$_facility'),
        load: () => Future.wait([api.get(api.p('/facilities')), api.get(api.p('/facilities/reservations'), query: {if (_facility != null) 'facilityId': _facility})]),
        builder: (context, d, reload) {
          final facilities = (d[0] as List).cast<Json>();
          final names = {for (final f in facilities) f['id']: f['name']};
          final list = (d[1] as List).cast<Json>();
          if (facilities.isEmpty) return ListView(children: [EmptyView(icon: Icons.meeting_room_rounded, title: 'Tesis eklenmemiş', text: s.isManager ? 'Toplantı salonu, havuz gibi tesisleri sağ üstten ekleyin.' : null, accent: Accent.structure(context))]);
          return ListView(padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [
            Wrap(spacing: 8, runSpacing: 8, children: [
              ChoiceChip(label: const Text('Hepsi'), selected: _facility == null, onSelected: (_) => setState(() => _facility = null)),
              for (final f in facilities) ChoiceChip(label: Text(f['name'] as String), selected: _facility == f['id'], onSelected: (_) => setState(() => _facility = f['id'] as String)),
            ]),
            const SizedBox(height: 12),
            if (list.isEmpty) EmptyView(icon: Icons.event_available_rounded, title: 'Önümüzdeki iki haftada rezervasyon yok', accent: Accent.structure(context)),
            for (final r in list) Card(child: ListTile(
              leading: IconTile(Icons.event_rounded, r['mine'] == true ? Accent.finance(context) : Accent.structure(context), size: 40),
              title: Text('${names[r['facilityId']] ?? 'Tesis'} · ${localTime(r['startsAtUtc'] as String)}', style: const TextStyle(fontWeight: FontWeight.w700)),
              subtitle: Text('${DateFormat('HH:mm').format(DateTime.parse(r['endsAtUtc'] as String).toLocal())} bitiş · ${r['mine'] == true ? 'Sizin' : r['unit'] ?? 'Dolu'}'),
              trailing: r['mine'] == true || s.isManager || s.isStaff ? IconButton(tooltip: 'İptal et', icon: Icon(Icons.close_rounded, color: context.c.danger), onPressed: () => _cancel(r)) : null,
            )),
          ]);
        },
      ),
    );
  }

  Future<void> _cancel(Json r) async {
    if (!await confirm(context, 'Rezervasyon iptal edilsin mi?', 'Saat başkalarına açılır.', ok: 'İptal et', danger: true)) return;
    final api = ref.read(apiProvider);
    try { await api.post(api.p('/facilities/reservations/${r['id']}/cancel')); if (mounted) setState(() => _v++); }
    on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }

  Future<void> _addFacility() async {
    final name = TextEditingController();
    final ok = await showDialog<bool>(context: context, builder: (c) => AlertDialog(title: const Text('Tesis ekle'),
        content: TextField(controller: name, autofocus: true, decoration: const InputDecoration(labelText: 'Adı', hintText: 'Ör. Toplantı salonu')),
        actions: [TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')), FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Ekle'))]));
    if (ok != true || name.text.trim().isEmpty) return;
    final api = ref.read(apiProvider);
    try { await api.post(api.p('/facilities'), {'name': name.text.trim(), 'maxConcurrentCapacity': 1}); if (mounted) setState(() => _v++); }
    on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }

  Future<void> _book() async {
    final api = ref.read(apiProvider);
    List<Json> units = const [], facilities = const [];
    try {
      units = await pickableUnits(api, ref.read(sessionProvider));
      facilities = ((await api.get(api.p('/facilities'))) as List).cast<Json>();
    } catch (_) {}
    if (!mounted || units.isEmpty || facilities.isEmpty) return;
    final unit = await pickUnit(context, units);
    if (unit == null || !mounted) return;
    var facility = _facility ?? facilities.first['id'] as String;
    final now = DateTime.now();
    var start = DateTime(now.year, now.month, now.day, now.hour + 1);
    var hours = 2;
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Rezervasyon yap', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        Wrap(spacing: 8, runSpacing: 8, children: [for (final f in facilities) ChoiceChip(label: Text(f['name'] as String), selected: facility == f['id'], onSelected: (_) => set(() => facility = f['id'] as String))]),
        const SizedBox(height: 10),
        OutlinedButton.icon(icon: const Icon(Icons.schedule_rounded), label: Text('Başlangıç: ${_time.format(start)}'), onPressed: () async {
          final d = await showDatePicker(context: c, initialDate: start, firstDate: DateTime.now(), lastDate: DateTime.now().add(const Duration(days: 60)), locale: const Locale('tr', 'TR'));
          if (d == null || !c.mounted) return;
          final t = await showTimePicker(context: c, initialTime: TimeOfDay.fromDateTime(start));
          set(() => start = DateTime(d.year, d.month, d.day, t?.hour ?? start.hour, t?.minute ?? 0));
        }),
        const SizedBox(height: 10),
        Wrap(spacing: 8, children: [for (final h in const [1, 2, 3, 4]) ChoiceChip(label: Text('$h saat'), selected: hours == h, onSelected: (_) => set(() => hours = h))]),
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Rezerve et')),
      ]))));
    if (ok != true) return;
    try {
      await api.post(api.p('/facilities/reservations'), {'facilityId': facility, 'unitId': unit,
        'startsAtUtc': start.toUtc().toIso8601String(), 'endsAtUtc': start.add(Duration(hours: hours)).toUtc().toIso8601String()});
      if (mounted) { toast(context, 'Rezervasyonunuz alındı.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

// ---------------------------------------------------------------- maintenance

class MaintenanceScreen extends ConsumerStatefulWidget {
  const MaintenanceScreen({super.key});
  @override
  ConsumerState<MaintenanceScreen> createState() => _MaintenanceState();
}

class _MaintenanceState extends ConsumerState<MaintenanceScreen> {
  int _v = 0;
  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final s = ref.watch(sessionProvider);
    final ops = s.isManager || s.isStaff;
    return Scaffold(
      appBar: AppBar(title: const Text('Bakım planı')),
      floatingActionButton: ops ? FloatingActionButton.extended(onPressed: _add, icon: const Icon(Icons.add_task_rounded), label: const Text('Bakım ekle')) : null,
      body: Loader<List<dynamic>>(
        key: ValueKey(_v),
        load: () async => await api.get(api.p('/maintenance/schedules')) as List,
        builder: (context, list, reload) {
          final items = list.cast<Json>()..sort((a, b) => (a['nextDueDate'] as String).compareTo(b['nextDueDate'] as String));
          if (items.isEmpty) return ListView(children: [EmptyView(icon: Icons.handyman_rounded, title: 'Bakım planı yok', text: 'Asansör, jeneratör, hidrofor gibi düzenli bakımları ekleyin; günü gelince görünür.', accent: Accent.structure(context))]);
          return ListView(padding: const EdgeInsets.fromLTRB(16, 8, 16, 96), children: [for (final m in items) Card(child: ListTile(
            leading: IconTile(Icons.handyman_rounded, m['isOverdue'] == true ? Accent.ticket(context) : Accent.structure(context), size: 40),
            title: Text(m['assetName'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
            subtitle: Text([if (m['vendorName'] != null) m['vendorName'], 'her ${m['intervalDays']} gün', 'sıradaki ${date(m['nextDueDate'] as String)}',
              if (m['lastCompletedDate'] != null) 'son ${date(m['lastCompletedDate'] as String)}'].join(' · '),
                style: TextStyle(color: m['isOverdue'] == true ? context.c.danger : null)),
            trailing: ops ? FilledButton.tonal(onPressed: () => _done(m), child: const Text('Yapıldı')) : (m['isOverdue'] == true ? Pill('Gecikti', fg: context.c.danger) : null),
          ))]);
        },
      ),
    );
  }

  Future<void> _done(Json m) async {
    if (!await confirm(context, '${m['assetName']} bakımı yapıldı mı?', 'Bugün yapıldı olarak işlenir; sıradaki tarih ${m['intervalDays']} gün sonrası olur.', ok: 'Yapıldı')) return;
    final api = ref.read(apiProvider);
    try { await api.post(api.p('/maintenance/schedules/${m['id']}/complete'), {'completedDate': null}); if (mounted) setState(() => _v++); }
    on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
  }

  Future<void> _add() async {
    final name = TextEditingController(), vendor = TextEditingController();
    var days = 30;
    var next = DateTime.now().add(const Duration(days: 30));
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Bakım ekle', style: Theme.of(c).textTheme.titleLarge), const SizedBox(height: 12),
        TextField(controller: name, decoration: const InputDecoration(labelText: 'Ne', hintText: 'Ör. Asansör aylık bakım')),
        const SizedBox(height: 10),
        TextField(controller: vendor, decoration: const InputDecoration(labelText: 'Firma (isteğe bağlı)')),
        const SizedBox(height: 10),
        Wrap(spacing: 8, children: [for (final e in const {30: 'Ayda bir', 90: '3 ayda bir', 180: '6 ayda bir', 365: 'Yılda bir'}.entries)
          ChoiceChip(label: Text(e.value), selected: days == e.key, onSelected: (_) => set(() { days = e.key; next = DateTime.now().add(Duration(days: e.key)); }))]),
        const SizedBox(height: 10),
        OutlinedButton.icon(icon: const Icon(Icons.event_rounded), label: Text('Sıradaki: ${DateFormat('dd.MM.yyyy').format(next)}'), onPressed: () async {
          final d = await showDatePicker(context: c, initialDate: next, firstDate: DateTime.now().subtract(const Duration(days: 365)), lastDate: DateTime.now().add(const Duration(days: 730)), locale: const Locale('tr', 'TR'));
          if (d != null) set(() => next = d);
        }),
        const SizedBox(height: 14),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Kaydet')),
      ]))));
    if (ok != true || name.text.trim().isEmpty) return;
    final api = ref.read(apiProvider);
    try {
      await api.post(api.p('/maintenance/schedules'), {'assetName': name.text.trim(), 'vendorName': vendor.text.trim().isEmpty ? null : vendor.text.trim(),
        'intervalDays': days, 'nextDueDate': DateFormat('yyyy-MM-dd').format(next)});
      if (mounted) setState(() => _v++);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}
