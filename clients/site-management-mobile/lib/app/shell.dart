import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/config.dart';
import '../core/session.dart';
import '../features/me/me_screens.dart';
import '../ui/widgets.dart';
import 'theme.dart';

class NavTab {
  const NavTab(this.path, this.label, this.icon, this.selected);
  final String path, label;
  final IconData icon, selected;
}

const _home = NavTab('/', 'Ana sayfa', Icons.home_outlined, Icons.home_rounded);
const _more = NavTab('/daha-fazla', 'Daha fazla', Icons.grid_view_outlined, Icons.grid_view_rounded);
const _account = NavTab('/hesap', 'Hesabım', Icons.person_outline_rounded, Icons.person_rounded);

/// 15.12.2026 (mobil Faz 0): at most five tabs, chosen by the user's main job in the selected site. Everything else is
/// under "Daha fazla"; notifications are the bell at the top of the home screen.
List<NavTab> tabsFor(SessionState s) {
  if (s.isBoard) {
    return const [_home,
      NavTab('/borclular', 'Borçlar', Icons.receipt_long_outlined, Icons.receipt_long_rounded),
      NavTab('/tahsilat', 'Tahsilat', Icons.volunteer_activism_outlined, Icons.volunteer_activism_rounded),
      NavTab('/talepler', 'Talepler', Icons.build_outlined, Icons.build_rounded),
      _more];
  }
  if (s.isAuditorOnly) {
    return const [_home, NavTab('/raporlar', 'Raporlar', Icons.bar_chart_outlined, Icons.bar_chart_rounded), _more];
  }
  if (s.isResident) {
    return const [_home,
      NavTab('/odemeler', 'Ödemeler', Icons.account_balance_wallet_outlined, Icons.account_balance_wallet_rounded),
      NavTab('/talepler', 'Talepler', Icons.build_outlined, Icons.build_rounded),
      NavTab('/duyurular', 'Duyurular', Icons.campaign_outlined, Icons.campaign_rounded),
      _account];
  }
  if (s.isStaff) {
    return const [_home,
      NavTab('/ziyaretciler', 'Ziyaretçi', Icons.badge_outlined, Icons.badge_rounded),
      NavTab('/kargolar', 'Kargo', Icons.inventory_2_outlined, Icons.inventory_2_rounded),
      NavTab('/talepler', 'Talepler', Icons.build_outlined, Icons.build_rounded),
      _account];
  }
  return const [_home, _account];
}

/// One entry of the "Daha fazla" screen.
class MoreItem {
  const MoreItem(this.label, this.icon, this.path, {this.hint, this.web = false});
  final String label, path;
  final String? hint;
  final IconData icon;
  final bool web;
}

/// The "Daha fazla" sections for the user's roles; tab destinations are left out.
List<(String, List<MoreItem>)> moreFor(SessionState s) {
  final tabs = tabsFor(s).map((t) => t.path).toSet();
  List<MoreItem> keep(List<MoreItem> l) => l.where((i) => !tabs.contains(i.path)).toList();
  return [
    if (s.isBoard) ('Yönetim', keep([
      const MoreItem('Havale bildirimleri', Icons.notifications_active_rounded, '/havaleler', hint: 'Onay bekleyen havaleler'),
      const MoreItem('Borçlandırma', Icons.post_add_rounded, '/borclandirma', hint: 'Aidat, ısınma, Excel’den'),
      const MoreItem('Giderler', Icons.payments_rounded, '/giderler'),
      const MoreItem('Ödenecekler', Icons.event_note_rounded, '/odenecekler', hint: 'Faturalar, maaş ve bakım; fatura fotoğrafından'),
      const MoreItem('Daireler ve sakinler', Icons.apartment_rounded, '/daireler'),
      const MoreItem('Genel kurul', Icons.account_balance_rounded, '/genel-kurul', hint: 'Çağrı, hazirun, oylama ve tutanak'),
      if (s.isManager) const MoreItem('Duyuru ve mesaj', Icons.campaign_rounded, '/mesaj'),
      if (s.isManager) const MoreItem('Üyeler ve davetler', Icons.group_add_rounded, '/uyeler'),
      if (s.isManager) const MoreItem('Site ayarları', Icons.tune_rounded, '/ayarlar'),
    ])),
    if (s.isOversight) ('Raporlar', keep([const MoreItem('Raporlar', Icons.bar_chart_rounded, '/raporlar', hint: 'Bakiye, gelir-gider, mizan, Excel ve PDF')])),
    if (s.isResident && s.isBoard) ('Dairem', [const MoreItem('Ödemelerim', Icons.account_balance_wallet_rounded, '/odemeler')]),
    if (s.isStaff || s.isBoard) ('Site yaşamı', keep([
      const MoreItem('Ziyaretçiler', Icons.badge_rounded, '/ziyaretciler'),
      const MoreItem('Kargolar', Icons.inventory_2_rounded, '/kargolar'),
      const MoreItem('Rezervasyonlar', Icons.event_available_rounded, '/rezervasyonlar'),
      const MoreItem('Bakım planı', Icons.handyman_rounded, '/bakim'),
    ])),
    ('Genel', keep([
      const MoreItem('Duyurular', Icons.campaign_rounded, '/duyurular'),
      // 21.12.2026: the condominium law, readable and searchable.
      const MoreItem('Mevzuat', Icons.menu_book_rounded, '/mevzuat', hint: 'Kat Mülkiyeti Kanunu, aranabilir'),
      const MoreItem('Bildirimler', Icons.notifications_rounded, '/bildirimler'),
      const MoreItem('Hesabım', Icons.person_rounded, '/hesap'),
    ])),
    if (s.isManager) ('Web panelde', [
      const MoreItem('Banka ekstresi yükle', Icons.upload_file_rounded, '/panel/yonetim/ekstre', web: true, hint: 'Büyük dosya; bilgisayardan daha rahat'),
      const MoreItem('Kartla ödeme ve dönem kilidi', Icons.credit_card_rounded, '/panel/yonetim/ayarlar', web: true),
    ]),
  ].where((s) => s.$2.isNotEmpty).toList();
}

/// The routes that exist; a "Daha fazla" item whose screen comes in a later phase is hidden until then.
const builtRoutes = {'/', '/odemeler', '/talepler', '/havaleler', '/tahsilat', '/bildirimler', '/hesap', '/duyurular', '/raporlar', '/mesaj', '/daha-fazla',
  '/borclular', '/giderler', '/odenecekler', '/borclandirma', '/daireler', '/uyeler', '/ayarlar', '/ziyaretciler', '/kargolar', '/rezervasyonlar', '/bakim', '/genel-kurul', '/mevzuat'};

List<NavTab> visibleTabs(SessionState s) => tabsFor(s).where((t) => builtRoutes.contains(t.path)).toList();

class AppShell extends ConsumerWidget {
  const AppShell({super.key, required this.location, required this.child});
  final String location;
  final Widget child;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    final tabs = visibleTabs(s);
    final i = tabs.lastIndexWhere((t) => t.path == '/' ? location == '/' : location.startsWith(t.path));
    final unread = ref.watch(unreadProvider).valueOrNull ?? 0;
    final home = location == '/';
    final wide = MediaQuery.sizeOf(context).width >= 600;
    final appBar = home
        ? AppBar(
            titleSpacing: 16,
            title: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text('Merhaba ${s.firstName}', style: Theme.of(context).textTheme.titleLarge),
              if (s.site != null) InkWell(
                onTap: s.sites.length > 1 ? () => _pickSite(context, ref) : null,
                child: Padding(padding: const EdgeInsets.symmetric(vertical: 2), child: Row(mainAxisSize: MainAxisSize.min, children: [
                  Flexible(child: Text('${s.site!.name} · ${s.roles.map((r) => Role.labels[r]).join(', ')}',
                      overflow: TextOverflow.ellipsis, style: TextStyle(fontSize: 13, color: context.c.text2))),
                  if (s.sites.length > 1) Icon(Icons.expand_more, size: 18, color: context.c.text2),
                ])),
              ),
            ]),
            actions: [
              IconButton(
                tooltip: unread > 0 ? 'Bildirimler, $unread okunmamış' : 'Bildirimler',
                onPressed: () => context.push('/bildirimler'),
                icon: Badge(isLabelVisible: unread > 0, label: Text('$unread'), child: const Icon(Icons.notifications_outlined))),
              const SizedBox(width: 4),
            ],
          )
        : null;
    final selected = i < 0 ? 0 : i;
    void go(int n) => context.go(tabs[n].path);
    if (wide && tabs.length > 1) {
      return Scaffold(
        appBar: appBar,
        body: Row(children: [
          NavigationRail(
            selectedIndex: selected, onDestinationSelected: go, labelType: NavigationRailLabelType.all,
            backgroundColor: context.c.surface, indicatorColor: context.c.brandSoft,
            destinations: [for (final t in tabs) NavigationRailDestination(icon: Icon(t.icon), selectedIcon: Icon(t.selected), label: Text(t.label))]),
          VerticalDivider(width: 1, color: context.c.border),
          Expanded(child: Center(child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 880), child: child))),
        ]),
      );
    }
    return Scaffold(
      appBar: appBar,
      body: child,
      // 15.12.2026: tab labels grow with the phone's text size only up to 120 % (five labels must fit one line).
      bottomNavigationBar: tabs.length < 2 ? null : MediaQuery(
        data: MediaQuery.of(context).copyWith(textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.2)),
        child: NavigationBar(
          selectedIndex: selected,
          onDestinationSelected: go,
          destinations: [for (final t in tabs) NavigationDestination(icon: Icon(t.icon), selectedIcon: Icon(t.selected), label: t.label, tooltip: t.label)],
        ),
      ),
    );
  }

  Future<void> _pickSite(BuildContext context, WidgetRef ref) async {
    final s = ref.read(sessionProvider);
    final id = await showModalBottomSheet<String>(context: context, showDragHandle: true, builder: (c) => SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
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

/// "Daha fazla": the user's other screens, grouped, with a hint line each.
class MoreScreen extends ConsumerWidget {
  const MoreScreen({super.key});
  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final s = ref.watch(sessionProvider);
    final sections = moreFor(s)
        .map((e) => (e.$1, e.$2.where((i) => i.web || builtRoutes.contains(i.path)).toList()))
        .where((e) => e.$2.isNotEmpty).toList();
    return Scaffold(
      appBar: AppBar(title: const Text('Daha fazla')),
      body: ListView(padding: const EdgeInsets.fromLTRB(16, 0, 16, 24), children: [
        for (final (title, items) in sections) Section(title: title, child: Card(child: Column(children: [
          for (final item in items) ListTile(
            leading: Icon(item.icon, color: context.c.brand),
            title: Text(item.label, style: const TextStyle(fontWeight: FontWeight.w700)),
            subtitle: item.hint == null ? null : Text(item.hint!),
            trailing: Icon(item.web ? Icons.open_in_new_rounded : Icons.chevron_right_rounded, color: context.c.text3),
            onTap: () => item.web
                ? launchUrl(Uri.parse('${AppConfig.webBaseUrl}${item.path}'), mode: LaunchMode.externalApplication)
                : context.push(item.path)),
        ]))),
      ]),
    );
  }
}
