import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../core/view.dart';
import '../features/messages/unread.dart';
import '../features/staff/workspace_screens.dart';
import '../ui/widgets.dart';
import 'theme.dart';

class NavTab {
  const NavTab(this.path, this.label, this.icon, this.selected);
  final String path, label;
  final IconData icon, selected;
}

const _messages = NavTab('/mesajlar', 'Mesajlar', Icons.chat_bubble_outline_rounded, Icons.chat_bubble_rounded);
const _me = NavTab('/ben', 'Ben', Icons.person_outline_rounded, Icons.person_rounded);
const guardianTabs = [
  NavTab('/cocuklar', 'Öğrenciler', Icons.family_restroom_outlined, Icons.family_restroom_rounded),
  _messages,
  NavTab('/duyurular', 'Duyurular', Icons.campaign_outlined, Icons.campaign_rounded),
  _me,
];
const teacherTabs = [
  NavTab('/bugun', 'Bugün', Icons.today_outlined, Icons.today_rounded),
  NavTab('/odevler', 'Ödevler', Icons.assignment_outlined, Icons.assignment_rounded),
  _messages,
  _me,
];
const ownerTabs = [
  NavTab('/ozet', 'Özet', Icons.space_dashboard_outlined, Icons.space_dashboard_rounded),
  NavTab('/odemeler', 'Ödemeler', Icons.payments_outlined, Icons.payments_rounded),
  NavTab('/giderler', 'Giderler', Icons.receipt_long_outlined, Icons.receipt_long_rounded),
  _messages,
  _me,
];

/// Every tab once, for the routes; which of them a user may open is [tabsOf].
final allTabs = {for (final t in [...guardianTabs, ...teacherTabs, ...ownerTabs]) t.path: t}.values.toList();
List<NavTab> tabsOf(AppView? view) => switch (view) { AppView.teacher => teacherTabs, AppView.owner => ownerTabs, _ => guardianTabs };

class AppShell extends ConsumerWidget {
  const AppShell({super.key, required this.path, required this.child});
  final String path;
  final Widget child;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final view = ref.watch(viewProvider), workspace = view.workspace;
    final tabs = tabsOf(view.view);
    final index = tabs.indexWhere((t) => t.path == path).clamp(0, tabs.length - 1);
    final unread = ref.watch(unreadProvider);
    void open(int i) {
      ref.read(unreadProvider.notifier).refresh();
      context.go(tabs[i].path);
    }
    Widget icon(NavTab t, IconData data) => t.path != _messages.path || unread == 0 ? Icon(data) : Stack(clipBehavior: Clip.none, children: [
          Icon(data), Positioned(left: 14, top: -8, child: CountBadge(unread, label: '$unread okunmamış yazışma'))]);
    // Another institution starts with fresh pages.
    final page = KeyedSubtree(key: ValueKey(workspace?.id), child: Center(child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 720), child: child)));
    final body = workspace?.readOnly != true ? page : Column(children: [const ReadOnlyNote(), Expanded(child: page)]);
    final wide = MediaQuery.sizeOf(context).width >= 720;
    return Scaffold(
        appBar: AppBar(
            title: workspace == null ? Text(tabs[index].label) : Column(crossAxisAlignment: CrossAxisAlignment.start, mainAxisSize: MainAxisSize.min, children: [
              Text(tabs[index].label),
              Text(workspace.name, maxLines: 1, overflow: TextOverflow.ellipsis, textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.2),
                  style: TextStyle(fontSize: 13, fontWeight: FontWeight.w400, color: context.colors.text2)),
            ]),
            actions: [if (view.hasChoice) IconButton(onPressed: () => chooseView(context), icon: const Icon(Icons.swap_horiz_rounded),
                tooltip: view.canBeGuardian ? 'Veli ya da kurum sayfalarına geç' : 'Başka kuruma geç')]),
        body: !wide ? body : Row(children: [
          NavigationRail(selectedIndex: index, onDestinationSelected: open, labelType: NavigationRailLabelType.all,
              destinations: [for (final t in tabs) NavigationRailDestination(icon: icon(t, t.icon), selectedIcon: icon(t, t.selected), label: Text(t.label))]),
          VerticalDivider(width: 1, color: context.colors.border),
          Expanded(child: body),
        ]),
        // Four or five labels must fit one line, so they grow with the phone's text size only up to 120 %.
        bottomNavigationBar: wide ? null : MediaQuery(
            data: MediaQuery.of(context).copyWith(textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.2)),
            child: NavigationBar(selectedIndex: index, onDestinationSelected: open,
                destinations: [for (final t in tabs) NavigationDestination(icon: icon(t, t.icon), selectedIcon: icon(t, t.selected), label: t.label)])));
  }
}
