import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../features/messages/unread.dart';
import '../ui/widgets.dart';
import 'theme.dart';

class NavTab {
  const NavTab(this.path, this.label, this.icon, this.selected);
  final String path, label;
  final IconData icon, selected;
}

const _messages = NavTab('/mesajlar', 'Mesajlar', Icons.chat_bubble_outline_rounded, Icons.chat_bubble_rounded);
const guardianTabs = [
  NavTab('/cocuklar', 'Öğrenciler', Icons.family_restroom_outlined, Icons.family_restroom_rounded),
  _messages,
  NavTab('/duyurular', 'Duyurular', Icons.campaign_outlined, Icons.campaign_rounded),
  NavTab('/ben', 'Ben', Icons.person_outline_rounded, Icons.person_rounded),
];

class AppShell extends ConsumerWidget {
  const AppShell({super.key, required this.path, required this.child});
  final String path;
  final Widget child;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    const tabs = guardianTabs;
    final index = tabs.indexWhere((t) => t.path == path).clamp(0, tabs.length - 1);
    final unread = ref.watch(unreadProvider);
    void open(int i) {
      ref.read(unreadProvider.notifier).refresh();
      context.go(tabs[i].path);
    }
    Widget icon(NavTab t, IconData data) => t.path != _messages.path || unread == 0 ? Icon(data) : Stack(clipBehavior: Clip.none, children: [
          Icon(data), Positioned(left: 14, top: -8, child: CountBadge(unread, label: '$unread okunmamış yazışma'))]);
    final body = Center(child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 720), child: child));
    final wide = MediaQuery.sizeOf(context).width >= 720;
    return Scaffold(
        appBar: AppBar(title: Text(tabs[index].label)),
        body: !wide ? body : Row(children: [
          NavigationRail(selectedIndex: index, onDestinationSelected: open, labelType: NavigationRailLabelType.all,
              destinations: [for (final t in tabs) NavigationRailDestination(icon: icon(t, t.icon), selectedIcon: icon(t, t.selected), label: Text(t.label))]),
          VerticalDivider(width: 1, color: context.colors.border),
          Expanded(child: body),
        ]),
        // Four labels must fit one line, so they grow with the phone's text size only up to 120 %.
        bottomNavigationBar: wide ? null : MediaQuery(
            data: MediaQuery.of(context).copyWith(textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.2)),
            child: NavigationBar(selectedIndex: index, onDestinationSelected: open,
                destinations: [for (final t in tabs) NavigationDestination(icon: icon(t, t.icon), selectedIcon: icon(t, t.selected), label: t.label)])));
  }
}
