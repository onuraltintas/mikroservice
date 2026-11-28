import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../core/session.dart';
import '../features/me/me_screens.dart';
import 'theme.dart';

class NavTab {
  const NavTab(this.path, this.label, this.icon, this.selected);
  final String path, label;
  final IconData icon, selected;
}

/// Tabs depend on the role in the selected site: residents see payments, managers see transfer notices and collections,
/// auditors see reports.
List<NavTab> tabsFor(SessionState s) => [
      const NavTab('/', 'Ana sayfa', Icons.home_outlined, Icons.home_rounded),
      if (s.isResident && !s.isBoard) const NavTab('/odemeler', 'Ödemeler', Icons.account_balance_wallet_outlined, Icons.account_balance_wallet_rounded),
      if (s.isBoard) const NavTab('/havaleler', 'Havaleler', Icons.notifications_active_outlined, Icons.notifications_active_rounded),
      if (s.isBoard) const NavTab('/tahsilat', 'Tahsilat', Icons.volunteer_activism_outlined, Icons.volunteer_activism_rounded),
      if (s.isAuditorOnly) const NavTab('/raporlar', 'Raporlar', Icons.bar_chart_outlined, Icons.bar_chart_rounded),
      if (!s.isBoard) const NavTab('/talepler', 'Talepler', Icons.build_outlined, Icons.build_rounded),
      const NavTab('/bildirimler', 'Bildirimler', Icons.notifications_outlined, Icons.notifications_rounded),
      const NavTab('/hesap', 'Hesabım', Icons.person_outline_rounded, Icons.person_rounded),
    ];

class AppShell extends ConsumerWidget {
  const AppShell({super.key, required this.location, required this.child});
  final String location;
  final Widget child;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    final tabs = tabsFor(s);
    final i = tabs.lastIndexWhere((t) => t.path == '/' ? location == '/' : location.startsWith(t.path));
    final unread = ref.watch(unreadProvider).valueOrNull ?? 0;
    final home = location == '/';
    return Scaffold(
      appBar: home
          ? AppBar(
              titleSpacing: 16,
              title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text('Merhaba ${s.firstName}', style: Theme.of(context).textTheme.titleLarge),
                if (s.site != null) GestureDetector(
                  onTap: s.sites.length > 1 ? () => _pickSite(context, ref) : null,
                  child: Row(mainAxisSize: MainAxisSize.min, children: [
                    Flexible(child: Text('${s.site!.name} · ${s.roles.map((r) => Role.labels[r]).join(', ')}',
                        overflow: TextOverflow.ellipsis, style: TextStyle(fontSize: 13, color: context.c.text3))),
                    if (s.sites.length > 1) Icon(Icons.expand_more, size: 18, color: context.c.text3),
                  ]),
                ),
              ]),
            )
          : null,
      body: child,
      bottomNavigationBar: NavigationBar(
        selectedIndex: i < 0 ? 0 : i,
        onDestinationSelected: (n) => context.go(tabs[n].path),
        destinations: [
          for (final t in tabs) NavigationDestination(
            icon: t.path == '/bildirimler' && unread > 0 ? Badge(label: Text('$unread'), child: Icon(t.icon)) : Icon(t.icon),
            selectedIcon: Icon(t.selected),
            label: t.label,
          ),
        ],
      ),
    );
  }

  Future<void> _pickSite(BuildContext context, WidgetRef ref) async {
    final s = ref.read(sessionProvider);
    final id = await showModalBottomSheet<String>(context: context, builder: (c) => SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
      const ListTile(title: Text('Site seçin', style: TextStyle(fontWeight: FontWeight.w800))),
      for (final site in s.sites) ListTile(
        leading: Icon(site.id == s.siteId ? Icons.radio_button_checked : Icons.radio_button_off, color: c.c.brand),
        title: Text(site.name), subtitle: Text(site.roles.map((r) => Role.labels[r]).join(' · ')),
        onTap: () => Navigator.pop(c, site.id)),
    ])));
    if (id != null) {
      await ref.read(sessionProvider.notifier).select(id);
      if (context.mounted) context.go('/');
    }
  }
}
