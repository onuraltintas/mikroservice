import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../core/session.dart';
import '../features/messages/unread.dart';
import '../ui/widgets.dart';
import 'theme.dart';

class NavTab {
  const NavTab(this.path, this.label, this.icon, this.selected);
  final String path, label;
  final IconData icon, selected;
}

const _messages = NavTab('/mesajlar', 'Mesajlar', Icons.chat_bubble_outline_rounded, Icons.chat_bubble_rounded);
const _me = NavTab('/ben', 'Ben', Icons.person_outline_rounded, Icons.person_rounded);
const studentTabs = [
  NavTab('/bugun', 'Bugün', Icons.today_outlined, Icons.today_rounded),
  NavTab('/plan', 'Plan', Icons.calendar_month_outlined, Icons.calendar_month_rounded),
  NavTab('/odevler', 'Ödevler', Icons.assignment_outlined, Icons.assignment_rounded),
  _messages, _me,
];
const parentTabs = [
  NavTab('/cocuklarim', 'Çocuklarım', Icons.family_restroom_outlined, Icons.family_restroom_rounded),
  _messages,
  NavTab('/duyurular', 'Duyurular', Icons.campaign_outlined, Icons.campaign_rounded),
  _me,
];
final allTabs = {...studentTabs, ...parentTabs}.toList();

List<NavTab> tabsFor(UserRole? role) => role == UserRole.parent ? parentTabs : studentTabs;

class AppShell extends ConsumerWidget {
  const AppShell({super.key, required this.path, required this.child});
  final String path;
  final Widget child;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final tabs = tabsFor(ref.watch(sessionProvider.select((s) => s.account?.role)));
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
        // Five labels must fit one line, so they grow with the phone's text size only up to 120 %.
        bottomNavigationBar: wide ? null : MediaQuery(
            data: MediaQuery.of(context).copyWith(textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.2)),
            child: NavigationBar(selectedIndex: index, onDestinationSelected: open,
                destinations: [for (final t in tabs) NavigationDestination(icon: icon(t, t.icon), selectedIcon: icon(t, t.selected), label: t.label)])));
  }
}
