import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../app/theme.dart';
import '../../core/config.dart';
import '../../core/money_lock.dart';
import '../../core/prefs.dart';
import '../../core/session.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';
import '../staff/workspace_screens.dart';

class MeScreen extends ConsumerWidget {
  const MeScreen({super.key});

  Future<void> _signOut(BuildContext context, WidgetRef ref) async {
    final session = ref.read(sessionProvider.notifier);
    final yes = await showDialog<bool>(context: context, builder: (c) => AlertDialog(
        title: const Text('Çıkış yapılsın mı?'), content: const Text('Tekrar girmek için e-postanız ve şifreniz gerekir.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
          TextButton(onPressed: () => Navigator.pop(c, true), child: const Text('Çıkış yap')),
        ]));
    if (yes == true) await session.signOut();
  }

  Future<void> _openLegal(BuildContext context, String slug) async {
    var opened = false;
    try {
      opened = await launchUrl(Uri.parse('${AppConfig.webBaseUrl}/yasal/$slug'), mode: LaunchMode.externalApplication);
    } catch (_) {}
    if (!opened && context.mounted) toast(context, 'Sayfa açılamadı. maxkampus.com adresinin altındaki bağlantılardan da okuyabilirsiniz.');
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final account = ref.watch(sessionProvider).account;
    if (account == null) return const SizedBox.shrink();
    final view = ref.watch(viewProvider);
    final text = Theme.of(context).textTheme;
    return ListView(padding: const EdgeInsets.all(16), children: [
      Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text(account.fullName.isEmpty ? account.email : account.fullName, style: text.titleMedium),
        if (account.fullName.isNotEmpty) Text(account.email, style: TextStyle(color: context.colors.text2)),
        const SizedBox(height: 4),
        Text(view.workspace == null ? 'Veli hesabı' : '${view.workspace!.roleLabel} · ${view.workspace!.name}', style: TextStyle(color: context.colors.text2)),
      ])),
      if (view.hasChoice) ...[
        const SizedBox(height: 16),
        Panel(padding: EdgeInsets.zero, child: ListTile(minTileHeight: 56, leading: Icon(Icons.swap_horiz_rounded, color: context.colors.brandText),
            title: Text(view.canBeGuardian ? 'Veli ya da kurum sayfalarına geç' : 'Başka kuruma geç'),
            trailing: Icon(Icons.chevron_right_rounded, color: context.colors.text2), onTap: () => chooseView(context))),
      ],
      const SizedBox(height: 16),
      Panel(padding: EdgeInsets.zero, child: Column(children: [
        for (final (path, label, icon) in [
          if (view.workspace?.seesPay == true) const ('/hakedis', 'Hakedişim', Icons.payments_outlined),
          const ('/bildirimler', 'Bildirimler', Icons.notifications_outlined),
          const ('/bildirim-tercihleri', 'Bildirim tercihleri', Icons.tune_rounded),
        ])
          ListTile(minTileHeight: 56, leading: Icon(icon, color: context.colors.brandText), title: Text(label),
              trailing: Icon(Icons.chevron_right_rounded, color: context.colors.text2), onTap: () => context.push(path)),
        if (view.view == AppView.owner) SwitchListTile(secondary: Icon(Icons.lock_outline_rounded, color: context.colors.brandText), value: ref.watch(moneyLockProvider).on,
            title: const Text('Para ekranlarını kilitle'), subtitle: const Text('Tutarlar, ödemeler ve giderler telefonun kilidiyle açılır.'),
            onChanged: (on) async {
              final problem = await ref.read(moneyLockProvider.notifier).set(on);
              if (problem != null && context.mounted) toast(context, problem);
            }),
      ])),
      const SizedBox(height: 16),
      Panel(padding: const EdgeInsets.symmetric(vertical: 12), child: RadioGroup<ThemeMode>(
          groupValue: ref.watch(themeModeProvider),
          onChanged: (m) { if (m != null) ref.read(themeModeProvider.notifier).choose(m); },
          child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: Text('Görünüm', style: text.titleMedium)),
            for (final (mode, label) in const [(ThemeMode.light, 'Açık'), (ThemeMode.dark, 'Koyu'), (ThemeMode.system, 'Telefonun ayarına göre')])
              RadioListTile<ThemeMode>(value: mode, title: Text(label)),
          ]))),
      const SizedBox(height: 16),
      // User decision 17.11.2026: no erasure button; the same words as on the website say where to ask.
      Panel(padding: const EdgeInsets.symmetric(vertical: 12), child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Padding(padding: const EdgeInsets.symmetric(horizontal: 16), child: Text('Gizlilik ve hesabınızın silinmesi', style: text.titleMedium)),
        for (final (slug, label) in const [('privacy', 'Gizlilik politikası'), ('kvkk', 'KVKK aydınlatma metni')])
          ListTile(minTileHeight: 52, title: Text(label), trailing: Icon(Icons.open_in_new_rounded, size: 20, color: context.colors.text2), onTap: () => _openLegal(context, slug)),
        Padding(padding: const EdgeInsets.fromLTRB(16, 4, 16, 0), child: Text(
            'Hesabınızın ve bilgilerinizin silinmesini isterseniz, KVKK aydınlatma metnindeki veri sorumlusu iletişim adresine yazabilirsiniz.', style: TextStyle(color: context.colors.text2))),
      ])),
      const SizedBox(height: 16),
      OutlinedButton.icon(onPressed: () => _signOut(context, ref), icon: const Icon(Icons.logout_rounded), label: const Text('Çıkış yap')),
      const SizedBox(height: 24),
      Text('maxkampüs bir eduivme markasıdır.\n© 2026 ONAL Yazılım ve Otomasyon. Tüm hakları saklıdır.', textAlign: TextAlign.center,
          style: TextStyle(fontSize: 13, color: context.colors.text2)),
    ]);
  }
}
