import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

/// The choices of one category. SMS and WhatsApp are not offered yet, but the stored choice is sent back unchanged.
@immutable
class Preference {
  const Preference(this.json);
  final Json json;
  String get category => '${json['category']}';
  String get label => asText(json['label']) ?? category;
  bool get emailEditable => json['emailEditable'] != false;
  bool get pushAvailable => json['pushAvailable'] == true;
  bool on(String channel) => channel == 'push' ? json['push'] != false : json[channel] == true;
  Preference change(String channel, bool value) => Preference({...json, channel: value});
  Json get update => {'category': category, 'inApp': on('inApp'), 'email': on('email'), 'push': on('push')};

  List<String> get audience => [for (final a in (json['audience'] is List ? json['audience'] as List : const [])) '$a'];

  /// Only the categories meant for the account's own roles; student categories stay hidden.
  static List<Preference> list(dynamic raw, Account? account) => [
        for (final p in asMaps(raw is Map ? raw['data'] : raw).map(Preference.new))
          if (account != null && (account.isGuardian && p.audience.contains('Guardian') || account.isStaff && p.audience.contains('Staff'))) p,
      ];
}

class PreferencesScreen extends ConsumerStatefulWidget {
  const PreferencesScreen({super.key});
  static const path = '/api/course-management/notifications/preferences';
  @override
  ConsumerState<PreferencesScreen> createState() => _PreferencesScreenState();
}

class _PreferencesScreenState extends ConsumerState<PreferencesScreen> {
  List<Preference> _items = const [];
  bool _busy = false;

  Future<bool> _load() async {
    final raw = await ref.read(apiProvider).get(PreferencesScreen.path);
    if (mounted) _items = Preference.list(raw, ref.read(sessionProvider).account);
    return true;
  }

  /// Saved at once; a choice that could not be saved goes back.
  Future<void> _change(Preference before, String channel, bool value) async {
    final after = before.change(channel, value);
    void show(Preference p) => _items = [for (final x in _items) x.category == p.category ? p : x];
    setState(() {
      _busy = true;
      show(after);
    });
    try {
      await ref.read(apiProvider).put(PreferencesScreen.path, {'preferences': [after.update]});
    } on ApiError catch (e) {
      if (mounted) {
        setState(() => show(before));
        toast(context, e.message);
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => SubPage(title: 'Bildirim tercihleri', child: Loader<bool>(load: _load, builder: (context, _) =>
      ListView.separated(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), itemCount: _items.length + 1,
          separatorBuilder: (_, _) => const SizedBox(height: 12),
          itemBuilder: (context, i) => i == 0
              ? Text('Hangi haberleri nereden almak istediğinizi seçin. Seçiminiz hemen kaydedilir.', style: TextStyle(color: context.colors.text2))
              : _card(_items[i - 1]))));

  Widget _card(Preference p) => Panel(padding: const EdgeInsets.symmetric(vertical: 12), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: Semantics(header: true, child: Text(p.label, style: const TextStyle(fontWeight: FontWeight.w700)))),
        for (final (channel, label) in [('inApp', 'Uygulamada'), if (p.pushAvailable) ('push', 'Telefon bildirimi'), if (p.emailEditable) ('email', 'E-posta')])
          SwitchListTile(value: p.on(channel), title: Text(label), onChanged: _busy ? null : (v) => _change(p, channel, v)),
      ]));
}
