import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/links.dart';
import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/config.dart';
import '../../core/format.dart';
import '../../core/prefs.dart';
import '../../core/push.dart';
import '../../core/reminders.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

class Category {
  const Category(this.label, this.icon, this.accent);
  final String label;
  final IconData icon;
  final Accent Function(BuildContext) accent;
  static const all = {
    'borc': Category('Borç', Icons.receipt_long_rounded, Accent.finance),
    'hatirlatma': Category('Hatırlatma', Icons.event_rounded, Accent.announce),
    'odeme': Category('Ödeme', Icons.check_circle_rounded, Accent.payment),
    'bildirim': Category('Havale bildirimi', Icons.notifications_active_rounded, Accent.notice),
    'duyuru': Category('Duyuru', Icons.campaign_rounded, Accent.announce),
    'talep': Category('Talep', Icons.build_rounded, Accent.ticket),
    'kargo': Category('Kargo', Icons.inventory_2_rounded, Accent.structure),
    'ziyaretci': Category('Ziyaretçi', Icons.qr_code_rounded, Accent.member),
    'uyelik': Category('Üyelik', Icons.group_rounded, Accent.member),
  };
  static Category of(String c) => all[c] ?? Category(c, Icons.notifications_rounded, Accent.notice);
  static const mandatory = ['borc', 'hatirlatma', 'odeme'];
}

/// Unread count for the bottom-bar badge; refreshed when the inbox changes.
final unreadProvider = FutureProvider.autoDispose<int>((ref) async {
  final s = ref.watch(sessionProvider);
  if (!s.signedIn) return 0;
  final api = ref.read(apiProvider);
  final r = await api.get('/api/notifications/inbox?app=site-takip') as Json;
  return r['unreadCount'] as int;
});

class InboxScreen extends ConsumerStatefulWidget {
  const InboxScreen({super.key});
  @override
  ConsumerState<InboxScreen> createState() => _InboxState();
}

class _InboxState extends ConsumerState<InboxScreen> {
  int _v = 0;
  // The inbox lives in the shared notification service (28.11.2026).
  static const _base = '/api/notifications/inbox';

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Bildirimler'), actions: [
        TextButton(onPressed: () => _read(null), child: const Text('Tümünü okundu say')),
      ]),
      body: Loader<Json>(
        key: ValueKey(_v),
        load: () async => await api.get('$_base?app=site-takip') as Json,
        builder: (context, inbox, _) {
          final items = (inbox['items'] as List).cast<Json>();
          if (items.isEmpty) return ListView(children: [EmptyView(icon: Icons.notifications_none_rounded, title: 'Bildirim yok', text: 'Borç, ödeme ve duyurular burada görünür.')]);
          return ListView.separated(
            padding: const EdgeInsets.all(16), itemCount: items.length, separatorBuilder: (_, __) => const SizedBox(height: 8),
            itemBuilder: (context, i) {
              final n = items[i];
              final cat = Category.of(n['category'] as String);
              final unread = n['isRead'] != true;
              return Card(
                color: unread ? context.c.brandTint : null,
                child: ListTile(
                  leading: IconTile(cat.icon, cat.accent(context), size: 40),
                  title: Text(n['title'] as String, style: TextStyle(fontWeight: unread ? FontWeight.w800 : FontWeight.w600)),
                  subtitle: Text('${n['body']}\n${ago(n['createdAtUtc'] as String)}'),
                  isThreeLine: true,
                  trailing: n['link'] != null ? const Icon(Icons.chevron_right) : null,
                  onTap: () async {
                    if (unread) await _read(n['id'] as String);
                    final to = mobileRoute(n['link'] as String?);
                    if (to != null && context.mounted) context.push(to);
                  },
                ),
              );
            },
          );
        },
      ),
    );
  }

  Future<void> _read(String? id) async {
    try {
      await ref.read(apiProvider).post('$_base/read', {'app': 'site-takip', 'id': id});
      ref.invalidate(unreadProvider);
      if (mounted) setState(() => _v++);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}

class ProfileScreen extends ConsumerStatefulWidget {
  const ProfileScreen({super.key});
  @override
  ConsumerState<ProfileScreen> createState() => _ProfileState();
}

class _ProfileState extends ConsumerState<ProfileScreen> {
  static const _prefs = '/api/site-management/v1/me/notification-preferences';
  Json? _p;

  @override
  void initState() {
    super.initState();
    ref.read(apiProvider).get(_prefs).then((p) { if (mounted) setState(() => _p = p as Json); }).catchError((_) {});
  }

  static Widget _small(Widget s) => SizedBox(width: 48, child: FittedBox(fit: BoxFit.scaleDown, child: s));

  Future<void> _toggle(String list, String c) async {
    final l = ((_p![list] as List?) ?? const []).cast<String>().toList();
    l.contains(c) ? l.remove(c) : l.add(c);
    await _save({..._p!, list: l});
  }

  Future<void> _save(Json body) async {
    setState(() => _p = body);
    try {
      final p = await ref.read(apiProvider).put(_prefs, body) as Json;
      if (mounted) setState(() => _p = p);
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  /// 15.12.2026: account deletion from the app (Google Play, KVKK). The request is recorded and the company erases the
  /// account; the user is told what happens next. Paid dues stay in the site's books as the law requires.
  Future<void> _askDeletion() async {
    final reason = TextEditingController();
    final ok = await showDialog<bool>(context: context, builder: (c) => AlertDialog(
      title: const Text('Hesabınız silinsin mi?'),
      content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
        const Text('Hesabınız ve kişisel verileriniz (ad, telefon, e-posta) en geç 30 gün içinde silinir. Sitenin muhasebe kayıtlarındaki tutarlar yasa gereği kalır, adınız kaldırılır.'),
        const SizedBox(height: 12),
        TextField(controller: reason, maxLines: 2, decoration: const InputDecoration(labelText: 'Gerekçe (isteğe bağlı)')),
      ]),
      actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
        FilledButton(style: FilledButton.styleFrom(backgroundColor: c.c.danger), onPressed: () => Navigator.pop(c, true), child: const Text('Silinmesini istiyorum')),
      ],
    ));
    if (ok != true || !mounted) return;
    try {
      final r = await ref.read(apiProvider).post('/api/site-management/v1/me/deletion-request', {'reason': reason.text.trim()}) as Json;
      if (mounted) {
        await showDialog<void>(context: context, builder: (c) => AlertDialog(title: const Text('Talebiniz alındı'),
            content: Text(r['message'] as String? ?? ''), actions: [FilledButton(onPressed: () => Navigator.pop(c), child: const Text('Tamam'))]));
      }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final s = ref.watch(sessionProvider);
    final p = s.profile ?? const {};
    return Scaffold(
      appBar: AppBar(title: const Text('Hesabım')),
      body: ListView(padding: const EdgeInsets.all(16), children: [
        Card(child: ListTile(
          leading: CircleAvatar(backgroundColor: context.c.brandTint, foregroundColor: context.c.brandStrong,
              child: Text(s.firstName.isEmpty ? '?' : s.firstName[0].toUpperCase(), style: const TextStyle(fontWeight: FontWeight.w800))),
          title: Text((p['fullName'] as String?) ?? '', style: const TextStyle(fontWeight: FontWeight.w800)),
          subtitle: Text([p['email'], p['phoneNumber']].whereType<String>().join(' · ')),
        )),
        Section(title: 'Sitelerim', child: Card(child: Column(children: [
          for (final site in s.sites) ListTile(
            leading: Icon(site.id == s.siteId ? Icons.radio_button_checked : Icons.radio_button_off, color: context.c.brand),
            onTap: () async { await ref.read(sessionProvider.notifier).select(site.id); if (context.mounted) context.go('/'); },
            title: Text(site.name, style: const TextStyle(fontWeight: FontWeight.w700)),
            subtitle: Text(site.roles.map((r) => Role.labels[r]).join(' · '))),
          ListTile(leading: const Icon(Icons.add_home_work_rounded), title: const Text('Başka bir siteye katıl'), onTap: () => context.push('/katil')),
        ]))),
        if (_p != null) Section(title: 'Bildirim tercihleri', child: Card(child: Column(children: [
          const ListTile(dense: true, title: Text('Konu'), trailing: SizedBox(width: 168, child: Row(mainAxisAlignment: MainAxisAlignment.spaceAround,
              children: [Text('Telefon'), Text('E-posta'), Text('SMS')]))),
          for (final c in (_p!['categories'] as List).cast<String>()) ListTile(
            leading: Icon(Category.of(c).icon, color: Category.of(c).accent(context).fg),
            title: Text(Category.of(c).label),
            subtitle: Category.mandatory.contains(c) ? const Text('Telefon ve e-posta her zaman açık') : null,
            trailing: SizedBox(width: 168, child: Row(mainAxisAlignment: MainAxisAlignment.spaceAround, children: [
              _small(Switch(value: !(_p!['pushOff'] as List).contains(c), onChanged: Category.mandatory.contains(c) ? null : (_) => _toggle('pushOff', c))),
              _small(Switch(value: !(_p!['emailOff'] as List).contains(c), onChanged: Category.mandatory.contains(c) ? null : (_) => _toggle('emailOff', c))),
              ((_p!['smsCategories'] as List?) ?? const []).contains(c)
                  ? _small(Switch(value: !((_p!['smsOff'] as List?) ?? const []).contains(c), onChanged: (_) => _toggle('smsOff', c)))
                  : const SizedBox(width: 48, child: Center(child: Text('—'))),
            ]))),
          SwitchListTile(value: _p!['quietHours'] == true, onChanged: (v) => _save({..._p!, 'quietHours': v}),
              title: const Text('Sessiz saatler'), subtitle: const Text('22:00–08:00 arası bildirimler sabah gelir')),
          const _DueReminderSwitch(),
          ListTile(leading: const Icon(Icons.volume_up_rounded), title: const Text('Ses ve titreşim'),
              subtitle: const Text('Telefonun ayarlarında her bildirim türü için ayrı açılır, kısılır'),
              trailing: const Icon(Icons.open_in_new_rounded), onTap: Push.openSettings),
        ]))),
        Section(title: 'Görünüm', child: Card(child: Padding(padding: const EdgeInsets.all(12), child: SegmentedButton<ThemeMode>(
          segments: const [
            ButtonSegment(value: ThemeMode.system, label: Text('Telefon'), icon: Icon(Icons.brightness_auto_rounded)),
            ButtonSegment(value: ThemeMode.light, label: Text('Açık'), icon: Icon(Icons.light_mode_rounded)),
            ButtonSegment(value: ThemeMode.dark, label: Text('Koyu'), icon: Icon(Icons.dark_mode_rounded)),
          ],
          selected: {ref.watch(prefsProvider).theme},
          onSelectionChanged: (v) => ref.read(prefsProvider.notifier).setTheme(v.first),
        )))),
        Section(title: 'Yardım', child: Card(child: Column(children: [
          ListTile(leading: const Icon(Icons.language_rounded), title: const Text('Web paneli'), subtitle: const Text('Site kurulumu ve ayrıntılı yönetim'),
              onTap: () => launchUrl(Uri.parse('${AppConfig.webBaseUrl}/panel'), mode: LaunchMode.externalApplication)),
          ListTile(leading: const Icon(Icons.chat_rounded), title: const Text('Destek (WhatsApp)'),
              onTap: () => launchUrl(Uri.parse('https://wa.me/905057072005'), mode: LaunchMode.externalApplication)),
          ListTile(leading: const Icon(Icons.policy_rounded), title: const Text('KVKK ve gizlilik'),
              onTap: () => launchUrl(Uri.parse('${AppConfig.webBaseUrl}/yasal/kvkk'), mode: LaunchMode.inAppBrowserView)),
          ListTile(leading: Icon(Icons.person_remove_rounded, color: context.c.danger), title: Text('Hesabımı sil', style: TextStyle(color: context.c.danger)),
              subtitle: const Text('Hesabınız ve kişisel verileriniz silinir'), onTap: _askDeletion),
        ]))),
        const SizedBox(height: 16),
        OutlinedButton.icon(
          style: OutlinedButton.styleFrom(foregroundColor: context.c.danger),
          onPressed: () async { await ref.read(sessionProvider.notifier).logout(); if (context.mounted) context.go('/giris'); },
          icon: const Icon(Icons.logout_rounded), label: const Text('Çıkış yap')),
        const SizedBox(height: 8),
        Center(child: Text('OnAl Site Takip · ${date(DateTime.now().toIso8601String())}', style: TextStyle(color: context.c.text3, fontSize: 12))),
      ]),
    );
  }
}

/// 15.12.2026: the phone's own due-date reminders (3 days before, on the day, 3 days after), on or off for this phone.
class _DueReminderSwitch extends StatefulWidget {
  const _DueReminderSwitch();
  @override
  State<_DueReminderSwitch> createState() => _DueReminderSwitchState();
}

class _DueReminderSwitchState extends State<_DueReminderSwitch> {
  bool? _on;
  @override
  void initState() {
    super.initState();
    DueReminders.enabled().then((v) { if (mounted) setState(() => _on = v); });
  }

  @override
  Widget build(BuildContext context) => SwitchListTile(
    value: _on ?? true,
    onChanged: _on == null ? null : (v) async { setState(() => _on = v); await DueReminders.setEnabled(v); },
    title: const Text('Son ödeme hatırlatması'),
    subtitle: const Text('Bu telefon son ödeme gününden 3 gün önce, o gün ve gecikmede saat 10:00\'da hatırlatır'));
}
