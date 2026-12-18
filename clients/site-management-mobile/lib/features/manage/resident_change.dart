import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../core/api.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

/// 18.12.2026: the resident changes of the web panel on the phone: a new owner or tenant, and a tenant moving out with nobody
/// moving in. The debt of the person leaving stays with them; the server asks for that once and the manager confirms it.

String _iso(DateTime d) => '${d.year}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
String _tr(DateTime d) => '${d.day.toString().padLeft(2, '0')}.${d.month.toString().padLeft(2, '0')}.${d.year}';

/// Runs [send]; when the person leaving still owes, asks once and sends again with the acknowledgement. True = saved.
Future<bool> _withDebtCheck(BuildContext context, Future<void> Function(bool ack) send) async {
  try {
    await send(false);
    return true;
  } on ApiError catch (e) {
    if (e.code != 'Occupancy.OpenDebt') {
      if (context.mounted) toast(context, e.message, error: true);
      return false;
    }
    if (!context.mounted || !await confirm(context, 'Ödenmemiş borç var', e.message, ok: 'Borç onda kalsın')) return false;
    try {
      await send(true);
      return true;
    } on ApiError catch (e) {
      if (context.mounted) toast(context, e.message, error: true);
      return false;
    }
  }
}

/// A tenant moved out and nobody moved in: from the next charge run on, the owner pays. True = saved.
Future<bool> endTenancy(BuildContext context, WidgetRef ref, Json person) async {
  final api = ref.read(apiProvider);
  final start = DateTime.parse(person['startDate'] as String);
  final today = DateTime.now();
  final picked = await showDatePicker(context: context, helpText: '${person['fullName']} · dairedeki son günü',
      initialDate: today.isBefore(start) ? start : today, firstDate: start, lastDate: today.add(const Duration(days: 60)),
      locale: const Locale('tr', 'TR'));
  if (picked == null || !context.mounted) return false;
  if (!await confirm(context, 'Kiracı çıktı', '${person['fullName']} için son gün ${_tr(picked)}. Bu tarihten sonraki borçlar kat malikine yazılır.',
      ok: 'Kaydet')) {
    return false;
  }
  if (!context.mounted) return false;
  final ok = await _withDebtCheck(context, (ack) async =>
      api.post(api.p('/occupancies/${person['id']}/end'), {'lastDay': _iso(picked), 'acknowledgeOpenDebt': ack}));
  if (ok && context.mounted) toast(context, 'Kiracının çıkışı kaydedildi.');
  return ok;
}

/// A new owner (the flat was sold) or a new tenant moves in. True = saved.
Future<bool> showResidentChangeSheet(BuildContext context, WidgetRef ref, {required String unitId, required String label, required bool hasOwner}) async {
  final api = ref.read(apiProvider);
  final name = TextEditingController(), phone = TextEditingController(), email = TextEditingController();
  var role = hasOwner ? 2 : 1;
  var close = true;
  var day = DateTime.now();

  final go = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true,
    builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.only(bottom: MediaQuery.of(c).viewInsets.bottom),
      child: SingleChildScrollView(padding: const EdgeInsets.fromLTRB(20, 0, 20, 20), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Sakin değişikliği · $label', style: Theme.of(c).textTheme.titleLarge),
        const SizedBox(height: 12),
        SegmentedButton<int>(segments: const [ButtonSegment(value: 1, label: Text('Kat maliki')), ButtonSegment(value: 2, label: Text('Kiracı'))],
            selected: {role}, onSelectionChanged: (v) => set(() => role = v.first)),
        const SizedBox(height: 12),
        TextField(controller: name, textCapitalization: TextCapitalization.words, decoration: const InputDecoration(labelText: 'Ad soyad'), onChanged: (_) => set(() {})),
        const SizedBox(height: 10),
        TextField(controller: phone, keyboardType: TextInputType.phone, decoration: const InputDecoration(labelText: 'Telefon')),
        const SizedBox(height: 10),
        TextField(controller: email, keyboardType: TextInputType.emailAddress, decoration: const InputDecoration(labelText: 'E-posta')),
        ListTile(contentPadding: EdgeInsets.zero, leading: const Icon(Icons.event_rounded), title: Text('Başlangıç: ${_tr(day)}'),
            onTap: () async {
              final d = await showDatePicker(context: c, initialDate: day, firstDate: DateTime(2015), lastDate: DateTime.now().add(const Duration(days: 60)),
                  locale: const Locale('tr', 'TR'));
              if (d != null) set(() => day = d);
            }),
        SwitchListTile(contentPadding: EdgeInsets.zero, value: close, onChanged: (v) => set(() => close = v),
            title: Text('Önceki ${role == 1 ? 'malikin' : 'kiracının'} kaydını kapat'),
            subtitle: const Text('Son günü başlangıçtan bir gün önce olur. Ödenmemiş borcu onda kalır.')),
        const SizedBox(height: 8),
        FilledButton(onPressed: name.text.trim().isEmpty ? null : () => Navigator.pop(c, true), child: const Text('Kaydet')),
      ])),
    )),
  );
  if (go != true || !context.mounted) return false;
  final ok = await _withDebtCheck(context, (ack) async => api.post(api.p('/units/$unitId/transfer'), {
        'role': role, 'newFullName': name.text.trim(), 'phoneNumber': phone.text.trim().isEmpty ? null : phone.text.trim(),
        'email': email.text.trim().isEmpty ? null : email.text.trim(), 'effectiveDate': _iso(day),
        'closePreviousActiveOfSameRole': close, 'acknowledgeOpenDebt': ack,
      }));
  if (ok && context.mounted) toast(context, 'Sakin kaydedildi.');
  return ok;
}
