import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../ui/widgets.dart';
import 'guardian_api.dart';

/// The children the institutions linked to this account, grouped by institution.
class ChildrenScreen extends ConsumerWidget {
  const ChildrenScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) => Loader<List<Child>>(
      load: () => ref.read(guardianApiProvider).children(),
      isEmpty: (c) => c.isEmpty,
      empty: const StateMessage(icon: Icons.family_restroom_outlined, title: 'Henüz bağlı öğrenci yok',
          text: 'Kurum sizi veli olarak davet ettiğinde ve daveti kabul ettiğinizde çocuğunuz burada görünür. '
              'Daveti e-postanızdaki bağlantıdan kabul edebilirsiniz.'),
      builder: (context, children) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
        for (final group in childrenByInstitution(children)) ...[
          Padding(padding: const EdgeInsets.fromLTRB(4, 8, 4, 8), child: Semantics(header: true,
              child: Text(group.workspaceName, style: TextStyle(fontWeight: FontWeight.w700, color: context.colors.text2)))),
          for (final child in group.children) Padding(padding: const EdgeInsets.only(bottom: 10), child: Panel(padding: EdgeInsets.zero,
              child: ListTile(minTileHeight: 64, contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 4),
                  leading: CircleAvatar(backgroundColor: context.colors.brandSoft,
                      child: Text(child.name.isEmpty ? '?' : child.name.characters.first.toUpperCase(),
                          style: TextStyle(fontWeight: FontWeight.w700, color: context.colors.brandText))),
                  title: Text(child.name, style: const TextStyle(fontWeight: FontWeight.w700)),
                  subtitle: Text(relationshipText(child.relationship)),
                  trailing: Icon(Icons.chevron_right_rounded, color: context.colors.text2),
                  onTap: () => context.push('/cocuklar/${child.id}')))),
        ],
      ]));
}
