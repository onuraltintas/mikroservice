import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/session.dart';
import '../../core/view.dart';
import '../../ui/widgets.dart';

/// Shown to staff when there is no institution to open: the list could not be read, or it is empty.
class NoWorkspaceScreen extends ConsumerWidget {
  const NoWorkspaceScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final state = ref.watch(viewProvider);
    final failed = state.status == ViewStatus.failed;
    return Scaffold(body: SafeArea(child: Column(children: [
      Expanded(child: StateMessage(
          icon: failed ? Icons.wifi_off_rounded : Icons.apartment_rounded,
          title: failed ? 'Kurumunuz yüklenemedi' : 'Bağlı olduğunuz kurum yok',
          text: failed ? state.error ?? 'Bir sorun oluştu. Tekrar deneyin.'
              : 'Kurum sizi öğretmen olarak eklediğinde burada görünür. Kendi kurumunuzu maxkampus.com’dan açabilirsiniz.',
          action: failed ? 'Tekrar deneyin' : 'Yenile', onAction: () => ref.read(staffProvider.notifier).refresh())),
      TextButton(onPressed: () => ref.read(sessionProvider.notifier).signOut(), child: const Text('Çıkış yap')),
      const SizedBox(height: 16),
    ])));
  }
}

/// Lets a user with several institutions, or one who is also a guardian, pick whose pages to see.
Future<void> chooseView(BuildContext context) => showModalBottomSheet<void>(context: context, isScrollControlled: true, useSafeArea: true, showDragHandle: true,
    builder: (_) => const _ViewSheet());

class _ViewSheet extends ConsumerWidget {
  const _ViewSheet();

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final state = ref.watch(viewProvider);
    return SafeArea(child: RadioGroup<String>(
        groupValue: state.workspace?.id ?? guardianChoice,
        onChanged: (choice) {
          if (choice == null) return;
          ref.read(staffProvider.notifier).choose(choice);
          Navigator.pop(context);
        },
        child: ListView(shrinkWrap: true, padding: const EdgeInsets.only(bottom: 16), children: [
          Padding(padding: const EdgeInsets.fromLTRB(16, 0, 16, 8), child: Semantics(header: true,
              child: Text('Hangi sayfaları görmek istiyorsunuz?', style: Theme.of(context).textTheme.titleMedium))),
          for (final w in state.workspaces) RadioListTile<String>(value: w.id, title: Text(w.name), subtitle: Text(w.roleLabel)),
          if (state.canBeGuardian) const RadioListTile<String>(value: guardianChoice, title: Text('Veli sayfaları'), subtitle: Text('Çocuğunuzun bilgileri')),
        ])));
  }
}

/// The institution can be read but not changed (its plan ended, or it is being erased).
class ReadOnlyNote extends StatelessWidget {
  const ReadOnlyNote({super.key});
  @override
  Widget build(BuildContext context) => Semantics(container: true, child: Container(
      width: double.infinity, color: context.colors.muted, padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
      child: Text('Kurum salt okunur: kayıtları görebilirsiniz, değişiklik yapamazsınız.', style: TextStyle(color: context.colors.text, fontWeight: FontWeight.w600))));
}

/// Holds the place of a tab whose stage is not built yet (docs/MAXKAMPUS_MOBIL_PERSONEL_PLANI.md).
class ComingScreen extends StatelessWidget {
  const ComingScreen({super.key, required this.icon, required this.title});
  final IconData icon;
  final String title;
  @override
  Widget build(BuildContext context) => StateMessage(icon: icon, title: title,
      text: 'Bu bölüm uygulamaya henüz eklenmedi. Şimdilik maxkampus.com’daki panelden kullanabilirsiniz.');
}
