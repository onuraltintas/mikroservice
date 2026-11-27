import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_animate/flutter_animate.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:image_picker/image_picker.dart';
import 'package:qr_flutter/qr_flutter.dart';
import 'package:share_plus/share_plus.dart';
import '../../core/api/site_api_provider.dart';
import '../../core/auth/session_provider.dart';
import '../../core/theme/sm_theme.dart';
import '../../core/widgets/sm_widgets.dart';

class MainShellScreen extends ConsumerStatefulWidget {
  const MainShellScreen({super.key});

  @override
  ConsumerState<MainShellScreen> createState() => _MainShellScreenState();
}

class _MainShellScreenState extends ConsumerState<MainShellScreen> {
  int _tabIndex = 0;
  String? _generatedQr;
  bool _elevatorDone = false;

  @override
  Widget build(BuildContext context) {
    final session = ref.watch(sessionProvider);
    final mode = ref.watch(themeModeProvider);
    final isDark = mode == ThemeMode.dark;
    final role = session.activeRole;

    final navItems = _destinationsFor(role);
    if (_tabIndex >= navItems.length) _tabIndex = 0;

    return Scaffold(
      appBar: AppBar(
        title: InkWell(
          borderRadius: BorderRadius.circular(12),
          onTap: () => showRoleSwitcherSheet(context, role, (next) {
            ref.read(sessionProvider.notifier).switchRole(next);
            setState(() => _tabIndex = 0);
            showSmToast(context, '${next.label} görünümüne geçildi.');
          }),
          child: Padding(
            padding: const EdgeInsets.symmetric(vertical: 4, horizontal: 2),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(session.activePropertyName, style: const TextStyle(fontSize: 16, fontWeight: FontWeight.w800)),
                Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    Icon(role.icon, size: 14, color: Theme.of(context).colorScheme.primary),
                    const SizedBox(width: 4),
                    Text('${role.label} ▾', style: TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: Theme.of(context).colorScheme.primary)),
                  ],
                ),
              ],
            ),
          ),
        ),
        actions: [
          IconButton(
            onPressed: () => ref.read(themeModeProvider.notifier).state = isDark ? ThemeMode.light : ThemeMode.dark,
            icon: Icon(isDark ? Icons.light_mode_rounded : Icons.dark_mode_rounded),
            tooltip: isDark ? 'Açık Mod' : 'Koyu Mod',
          ),
          IconButton(
            onPressed: () {
              ref.read(sessionProvider.notifier).logout();
              context.go('/login');
            },
            icon: const Icon(Icons.logout_rounded),
            tooltip: 'Çıkış',
          ),
        ],
      ),
      body: AnimatedSwitcher(
        duration: const Duration(milliseconds: 220),
        child: KeyedSubtree(
          key: ValueKey('${role.name}_$_tabIndex'),
          child: _buildBody(role, _tabIndex),
        ),
      ),
      floatingActionButton: role == SmUserRole.propertyManager
          ? FloatingActionButton.extended(
              onPressed: _openManagerQuickActions,
              icon: const Icon(Icons.add_rounded),
              label: const Text('Hızlı İşlem', style: TextStyle(fontWeight: FontWeight.w800)),
            )
          : null,
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tabIndex,
        onDestinationSelected: (i) {
          HapticFeedback.selectionClick();
          setState(() => _tabIndex = i);
        },
        destinations: navItems,
      ),
    );
  }

  List<NavigationDestination> _destinationsFor(SmUserRole role) {
    switch (role) {
      case SmUserRole.propertyManager:
        return const [
          NavigationDestination(icon: Icon(Icons.dashboard_rounded), label: 'Kokpit'),
          NavigationDestination(icon: Icon(Icons.apartment_rounded), label: 'Daireler'),
          NavigationDestination(icon: Icon(Icons.account_balance_wallet_rounded), label: 'Finans'),
          NavigationDestination(icon: Icon(Icons.people_alt_rounded), label: 'Yetki & Tesis'),
        ];
      case SmUserRole.auditor:
        return const [
          NavigationDestination(icon: Icon(Icons.fact_check_rounded), label: 'Denetim'),
          NavigationDestination(icon: Icon(Icons.receipt_long_rounded), label: 'Harcamalar'),
          NavigationDestination(icon: Icon(Icons.history_edu_rounded), label: 'AuditLog'),
        ];
      case SmUserRole.owner:
      case SmUserRole.tenant:
        return const [
          NavigationDestination(icon: Icon(Icons.home_rounded), label: 'Özet'),
          NavigationDestination(icon: Icon(Icons.receipt_rounded), label: 'Hareketler'),
          NavigationDestination(icon: Icon(Icons.campaign_rounded), label: 'Duyuru'),
          NavigationDestination(icon: Icon(Icons.qr_code_2_rounded), label: 'Rezidans'),
        ];
    }
  }

  Widget _buildBody(SmUserRole role, int tab) {
    if (role == SmUserRole.propertyManager) {
      if (tab == 0) return _managerDashboard();
      if (tab == 1) return _managerUnits();
      if (tab == 2) return _managerFinance();
      return _managerMembersAndResidence();
    }
    if (role == SmUserRole.auditor) {
      if (tab == 0) return _auditorOverview();
      if (tab == 1) return _managerFinance(readOnly: true);
      return _auditLogList();
    }
    // Mülk Sahibi veya Kiracı
    final isOwner = role == SmUserRole.owner;
    if (tab == 0) return _residentOverview(isOwner: isOwner);
    if (tab == 1) return _residentTransactions(isOwner: isOwner);
    if (tab == 2) return _announcementsAndTickets();
    return _residenceQrAndAmenities();
  }

  // ---- 1. MANAGER SCREENS ----
  Widget _managerDashboard() {
    final data = ref.watch(siteDataProvider);
    return RefreshIndicator(
      onRefresh: () => ref.read(siteDataProvider.notifier).refresh(),
      child: ListView(
        padding: const EdgeInsets.fromLTRB(16, 12, 16, 96),
        children: [
          GridView.count(
            crossAxisCount: 2,
            shrinkWrap: true,
            physics: const NeverScrollableScrollPhysics(),
            mainAxisSpacing: 12,
            crossAxisSpacing: 12,
            childAspectRatio: 1.18,
            children: [
              SmKpiCard(
                title: 'Kasa & Banka',
                value: '₺ ${data.cashAndBankTl.toStringAsFixed(0)}',
                subtitle: data.isLive ? 'Canlı veri' : '+%11,4 geçen ay',
                icon: Icons.account_balance_rounded,
                gradientColors: const [SmColors.brandLight, SmColors.accentLight],
                delayMs: 0,
                onTap: () => setState(() => _tabIndex = 2),
              ),
              SmKpiCard(
                title: 'Tahsilat Oranı',
                value: '%${data.collectionRatePercent.toStringAsFixed(0)}',
                subtitle: 'Dönem tahsilatı',
                icon: Icons.pie_chart_rounded,
                gradientColors: const [SmColors.success, SmColors.brand2Light],
                delayMs: 60,
                onTap: () => setState(() => _tabIndex = 1),
              ),
              SmKpiCard(
                title: 'Geciken Alacak',
                value: '₺ ${data.overdueTl.toStringAsFixed(0)}',
                subtitle: 'KMK m.20 (%5)',
                icon: Icons.warning_amber_rounded,
                gradientColors: const [SmColors.danger, SmColors.warning],
                valueColor: SmColors.danger,
                delayMs: 120,
                onTap: () => showSmToast(context, 'Geciken daireler filtrelendi.', accent: SmColors.danger),
              ),
              SmKpiCard(
                title: 'Fişli / Fişsiz',
                value: '${data.documentedCount} / ${data.undocumentedCount}',
                subtitle: '${data.undocumentedCount} belgesiz harcama',
                icon: Icons.receipt_long_rounded,
                gradientColors: const [SmColors.warning, Color(0xFF4F46E5)],
                delayMs: 180,
                onTap: () => setState(() => _tabIndex = 2),
              ),
            ],
          ),
          const SizedBox(height: 16),
          Card(
            child: ListTile(
              leading: const CircleAvatar(backgroundColor: SmColors.brandSoftLight, child: Icon(Icons.sync_alt_rounded, color: SmColors.brandLight)),
              title: const Text('Çift Yönlü Banka Ekstresi (CSV / MT940)', style: TextStyle(fontWeight: FontWeight.w800)),
              subtitle: const Text('Gelen (+) ödemeleri ve giden (-) harcamaları otomatik işle'),
              trailing: const Icon(Icons.chevron_right_rounded),
              onTap: () => showSmToast(context, 'Ekstre içe aktarım sihirbazı hazır: 14 tahsilat + 3 harcama.'),
            ),
          ),
        ],
      ),
    );
  }

  Widget _managerUnits() {
    final demoUnits = [
      ('A-1', 'Ahmet Yılmaz', 'Kat Maliki', '₺ 0,00', 'Borçsuz', SmColors.success, SmColors.successSoft),
      ('A-2', 'Zeynep Kaya', 'Kiracı · Malik: M. Demir', '₺ 1.450,00', 'Yaklaşan', SmColors.warning, SmColors.warningSoft),
      ('A-3', 'Murat Özkan', 'Kat Maliki · 42 gün', '₺ 3.120,00', 'Gecikmiş', SmColors.danger, SmColors.dangerSoft),
    ];
    return ListView.separated(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 96),
      itemCount: demoUnits.length,
      separatorBuilder: (_, __) => const SizedBox(height: 10),
      itemBuilder: (ctx, i) {
        final u = demoUnits[i];
        return Card(
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Text('${u.$1} · ${u.$2}', style: const TextStyle(fontWeight: FontWeight.w800, fontSize: 16)),
                    SmStatusPill(label: u.$5, color: u.$6, bgColor: u.$7),
                  ],
                ),
                const SizedBox(height: 4),
                Text(u.$3, style: Theme.of(ctx).textTheme.bodyMedium),
                const SizedBox(height: 10),
                Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Text(u.$4, style: TextStyle(fontWeight: FontWeight.w800, fontSize: 16, color: u.$6)),
                    FilledButton.tonal(
                      onPressed: () => _openQuickPaymentSheet(u.$1, u.$2),
                      child: const Text('Hızlı Tahsilat'),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ).animate().fadeIn(delay: Duration(milliseconds: i * 60));
      },
    );
  }

  Future<void> _pickAndUploadReceipt(String expenseId) async {
    try {
      final picker = ImagePicker();
      final picked = await picker.pickImage(source: ImageSource.gallery, imageQuality: 85);
      if (picked == null) return;
      await ref.read(siteDataProvider.notifier).uploadReceiptAttachment(expenseId, picked.path, picked.name);
      if (!mounted) return;
      showSmToast(context, '${picked.name} fiş/fatura olarak yüklendi.', accent: SmColors.success);
    } catch (_) {
      if (!mounted) return;
      showSmToast(context, 'Fiş seçici bu cihazda açılamadı.');
    }
  }

  Widget _managerFinance({bool readOnly = false}) {
    final data = ref.watch(siteDataProvider);
    return ListView.separated(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 96),
      itemCount: data.expenses.length,
      separatorBuilder: (_, __) => const SizedBox(height: 8),
      itemBuilder: (ctx, i) {
        final exp = data.expenses[i];
        return Card(
          child: ListTile(
            leading: CircleAvatar(
              backgroundColor: exp.hasDocument ? SmColors.successSoft : SmColors.warningSoft,
              child: Icon(
                exp.hasDocument ? Icons.receipt_rounded : Icons.camera_alt_rounded,
                color: exp.hasDocument ? SmColors.success : SmColors.warning,
              ),
            ),
            title: Text(exp.title, style: const TextStyle(fontWeight: FontWeight.w700)),
            subtitle: Text('${exp.date} · ${exp.category} · ${exp.hasDocument ? 'Fişli / Faturalı' : 'Belgesiz'}'),
            trailing: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              crossAxisAlignment: CrossAxisAlignment.end,
              children: [
                Text('-₺ ${exp.amountTl.toStringAsFixed(0)}', style: const TextStyle(fontWeight: FontWeight.w800, color: SmColors.danger)),
                if (!readOnly && !exp.hasDocument)
                  const Text('+ Fiş Ekle', style: TextStyle(fontSize: 11, fontWeight: FontWeight.w700, color: SmColors.brandLight)),
              ],
            ),
            onTap: () {
              if (readOnly) {
                showSmToast(context, 'Denetmen görünümü (salt okunur): ${exp.hasDocument ? 'Belge ekli.' : 'Belgesiz harcama.'}');
              } else if (!exp.hasDocument) {
                _pickAndUploadReceipt(exp.id);
              } else {
                showSmToast(context, '48 saat içinde doğrudan düzenleme/silme (AuditLog kayıtlı) aktif.');
              }
            },
          ),
        );
      },
    );
  }

  Widget _managerMembersAndResidence() {
    final data = ref.watch(siteDataProvider);
    return ListView(
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 96),
      children: [
        if (data.joinRequests.isNotEmpty) ...[
          Text('Bekleyen Katılım Talepleri', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 8),
          ...data.joinRequests.map((req) => Card(
                margin: const EdgeInsets.only(bottom: 10),
                child: Padding(
                  padding: const EdgeInsets.all(14),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Row(
                        mainAxisAlignment: MainAxisAlignment.spaceBetween,
                        children: [
                          Text(req.fullName, style: const TextStyle(fontWeight: FontWeight.w800, fontSize: 15)),
                          SmStatusPill(
                            label: req.status == 1 ? 'Onay Bekliyor' : (req.status == 2 ? 'Onaylandı' : 'Reddedildi'),
                            color: req.status == 1 ? SmColors.warning : (req.status == 2 ? SmColors.success : SmColors.danger),
                            bgColor: req.status == 1 ? SmColors.warningSoft : (req.status == 2 ? SmColors.successSoft : SmColors.dangerSoft),
                          ),
                        ],
                      ),
                      const SizedBox(height: 4),
                      Text('${req.blockName.isNotEmpty ? '${req.blockName} · ' : ''}Daire ${req.unitNumber} · ${req.roleLabel}'),
                      if (req.status == 1) ...[
                        const SizedBox(height: 10),
                        Row(
                          mainAxisAlignment: MainAxisAlignment.end,
                          children: [
                            OutlinedButton(
                              onPressed: () {
                                ref.read(siteDataProvider.notifier).reviewJoinRequest(req.id, false);
                                showSmToast(context, '${req.fullName} talebi reddedildi.');
                              },
                              child: const Text('Reddet'),
                            ),
                            const SizedBox(width: 8),
                            FilledButton(
                              onPressed: () {
                                ref.read(siteDataProvider.notifier).reviewJoinRequest(req.id, true);
                                showSmToast(context, '${req.fullName} onaylandı ve daireye bağlandı.', accent: SmColors.success);
                              },
                              child: const Text('Onayla'),
                            ),
                          ],
                        ),
                      ],
                    ],
                  ),
                ),
              )),
          const SizedBox(height: 8),
        ],
        Card(
          child: ListTile(
            leading: const CircleAvatar(backgroundColor: SmColors.brandSoftLight, child: Icon(Icons.verified_user_rounded, color: SmColors.brandLight)),
            title: const Text('Denetmen Yetkilendir / Davet Et', style: TextStyle(fontWeight: FontWeight.w800)),
            subtitle: const Text('Ahmet Yılmaz (Kat Maliki) → Tek dokunuşla Denetmen yap'),
            trailing: FilledButton.tonal(
              onPressed: () => showSmToast(context, 'Ahmet Yılmaz\'a Denetmen yetkisi verildi (AuditLog kaydedildi).'),
              child: const Text('Yetki Ver'),
            ),
          ),
        ),
        const SizedBox(height: 10),
        Card(
          child: ListTile(
            leading: const CircleAvatar(backgroundColor: SmColors.warningSoft, child: Icon(Icons.build_circle_rounded, color: SmColors.warning)),
            title: const Text('Asansör Periyodik Bakım', style: TextStyle(fontWeight: FontWeight.w800)),
            subtitle: Text(_elevatorDone ? 'Güncel · Sonraki: 27 Ara 2026' : '2 gün kaldı · Otis Teknik'),
            trailing: FilledButton(
              onPressed: _elevatorDone
                  ? null
                  : () {
                      setState(() => _elevatorDone = true);
                      showSmToast(context, 'Periyodik bakım tamamlandı; sonraki tarih otomatik güncellendi.');
                    },
              child: Text(_elevatorDone ? 'Tamam' : 'Tamamla'),
            ),
          ),
        ),
      ],
    );
  }

  // ---- 2. AUDITOR SCREENS ----
  Widget _auditorOverview() {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Container(
          padding: const EdgeInsets.all(16),
          decoration: BoxDecoration(
            color: SmColors.accentLight.withValues(alpha: 0.12),
            borderRadius: BorderRadius.circular(18),
            border: Border.all(color: SmColors.accentLight.withValues(alpha: 0.4)),
          ),
          child: Row(
            children: [
              const Icon(Icons.fact_check_rounded, color: SmColors.accentLight, size: 28),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    const Text('Denetim Kurulu · Salt Okunur Mod', style: TextStyle(fontWeight: FontWeight.w800, color: SmColors.accentLight)),
                    Text('Tüm harcamalar, belgeler ve AuditLog değişiklikleri incelemeye açık.', style: Theme.of(context).textTheme.bodyMedium),
                  ],
                ),
              ),
            ],
          ),
        ),
        const SizedBox(height: 14),
        FilledButton.icon(
          onPressed: () async {
            try {
              await Share.share('Site Yönetimi — Dönemlik İşletme Defteri & Denetim Raporu (QuestPDF)');
            } catch (_) {
              if (!mounted) return;
              showSmToast(context, 'QuestPDF Denetim & Mizan Raporu paylaşıma hazır.');
            }
          },
          icon: const Icon(Icons.picture_as_pdf_rounded),
          label: const Text('Denetim Raporu PDF İndir / Paylaş'),
        ),
      ],
    );
  }

  Widget _auditLogList() {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: const [
        Card(
          child: ListTile(
            leading: Icon(Icons.edit_note_rounded, color: SmColors.warning),
            title: Text('ManagerLedgerEntryEdited', style: TextStyle(fontWeight: FontWeight.w800)),
            subtitle: Text('26 Kas · Eski: ₺15.000 → Yeni: ₺1.500 · Gerekçe: Sıfır fazla girildi (JSON snapshot)'),
          ),
        ),
        SizedBox(height: 8),
        Card(
          child: ListTile(
            leading: Icon(Icons.sync_rounded, color: SmColors.brandLight),
            title: Text('BankStatementApplied', style: TextStyle(fontWeight: FontWeight.w800)),
            subtitle: Text('26 Kas · 14 otomatik tahsilat, 3 otomatik harcama işlendi'),
          ),
        ),
      ],
    );
  }

  // ---- 3. OWNER & TENANT SCREENS ----
  Widget _residentOverview({required bool isOwner}) {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Container(
          padding: const EdgeInsets.all(20),
          decoration: BoxDecoration(
            gradient: const LinearGradient(colors: [SmColors.brandLight, SmColors.brand2Light, SmColors.accentLight]),
            borderRadius: BorderRadius.circular(22),
            boxShadow: const [BoxShadow(color: Color(0x440F766E), blurRadius: 24, offset: Offset(0, 10))],
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  const Text('A Blok · Daire 2', style: TextStyle(color: Colors.white70, fontWeight: FontWeight.w700)),
                  SmStatusPill(
                    label: isOwner ? 'Mülk Sahibi' : 'Kiracı',
                    color: Colors.white,
                    bgColor: Colors.white24,
                  ),
                ],
              ),
              const SizedBox(height: 10),
              Text(
                isOwner ? '₺ 2.500,00' : '₺ 1.450,00',
                style: const TextStyle(color: Colors.white, fontSize: 32, fontWeight: FontWeight.w900, fontFeatures: [FontFeature.tabularFigures()]),
              ),
              Text(
                isOwner ? 'Demirbaş Payı (Asansör Yenileme) · Son: 30 Kas' : 'Kasım 2026 İşletme Aidatı · Son: 30 Kas',
                style: const TextStyle(color: Colors.white70, fontSize: 13),
              ),
              const SizedBox(height: 16),
              Row(
                children: [
                  Expanded(
                    child: FilledButton(
                      style: FilledButton.styleFrom(backgroundColor: Colors.white, foregroundColor: SmColors.brandLight),
                      onPressed: () => showSmToast(context, 'BDDK Lisanslı POS (Komisyon şeffaf: %2,19) ödeme oturumu açılıyor...'),
                      child: const Text('Kartla Öde'),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: OutlinedButton(
                      style: OutlinedButton.styleFrom(foregroundColor: Colors.white, side: const BorderSide(color: Colors.white54)),
                      onPressed: () => showSmToast(context, 'Sitenin banka hesabı yönetici eklediğinde burada görünür.'),
                      child: const Text('IBAN Kopyala'),
                    ),
                  ),
                ],
              ),
            ],
          ),
        ).animate().fadeIn().scale(begin: const Offset(0.98, 0.98)),
        if (isOwner) ...[
          const SizedBox(height: 12),
          Card(
            child: ListTile(
              leading: const Icon(Icons.info_outline_rounded, color: SmColors.warning),
              title: const Text('Kiracı Aidat Özeti (KMK Bilgilendirme)', style: TextStyle(fontWeight: FontWeight.w700)),
              subtitle: const Text('Kiracınız Zeynep Kaya\'nın Kasım 2026 aidatı (₺ 1.450,00) vadesinde.'),
            ),
          ),
        ],
        const SizedBox(height: 12),
        Card(
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Text('Site Gelir-Gider Şeffaflık Özeti', style: Theme.of(context).textTheme.titleMedium),
                    const SmStatusPill(label: 'KVKK Uyumlu', color: SmColors.brandLight, bgColor: SmColors.brandSoftLight),
                  ],
                ),
                const SizedBox(height: 6),
                Text('Komşu dairelerin borçları gizlidir; yalnızca site geneli toplamlar gösterilir.', style: Theme.of(context).textTheme.bodyMedium),
                const SizedBox(height: 12),
                const Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Text('Gelir: ₺ 81.200', style: TextStyle(color: SmColors.success, fontWeight: FontWeight.w800)),
                    Text('Gider: ₺ 42.830', style: TextStyle(color: SmColors.danger, fontWeight: FontWeight.w800)),
                  ],
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }

  Widget _residentTransactions({required bool isOwner}) {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Card(
          child: ListTile(
            leading: const CircleAvatar(backgroundColor: SmColors.successSoft, child: Icon(Icons.check_rounded, color: SmColors.success)),
            title: Text(isOwner ? 'Ekim 2026 Demirbaş Taksiti' : 'Ekim 2026 Aidat Ödemesi', style: const TextStyle(fontWeight: FontWeight.w700)),
            subtitle: const Text('12 Eki 2026 · Havale/EFT'),
            trailing: TextButton(
              onPressed: () => showSmToast(context, 'QuestPDF Tahsilat Makbuzu indiriliyor...'),
              child: const Text('PDF Makbuz'),
            ),
          ),
        ),
      ],
    );
  }

  Widget _announcementsAndTickets() {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        FilledButton.icon(
          onPressed: () => showSmToast(context, 'Fotoğraflı Arıza / Talep oluşturma ekranı açıldı.'),
          icon: const Icon(Icons.add_a_photo_rounded),
          label: const Text('Fotoğraflı Arıza / Talep Bildir'),
        ),
        const SizedBox(height: 12),
        const Card(
          child: ListTile(
            leading: Icon(Icons.push_pin_rounded, color: SmColors.brandLight),
            title: Text('Asansör Periyodik Bakımı (28 Kasım)', style: TextStyle(fontWeight: FontWeight.w800)),
            subtitle: Text('A ve B blok asansörleri 10:00–12:00 arası bakıma alınacaktır.'),
          ),
        ),
      ],
    );
  }

  Widget _residenceQrAndAmenities() {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Card(
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              children: [
                Text('QR Ziyaretçi Ön Onayı', style: Theme.of(context).textTheme.titleLarge),
                const SizedBox(height: 6),
                Text('Misafiriniz için tek kullanımlık kapı QR kodu üretin.', style: Theme.of(context).textTheme.bodyMedium),
                const SizedBox(height: 14),
                FilledButton.icon(
                  onPressed: () {
                    setState(() => _generatedQr = 'SMQR-${DateTime.now().millisecondsSinceEpoch.toString().substring(7)}');
                    showSmToast(context, 'QR Ziyaretçi kodu üretildi: $_generatedQr');
                  },
                  icon: const Icon(Icons.qr_code_2_rounded),
                  label: const Text('Yeni QR Davet Kodu Üret'),
                ),
                if (_generatedQr != null) ...[
                  const SizedBox(height: 16),
                  Container(
                    padding: const EdgeInsets.all(12),
                    decoration: BoxDecoration(color: Colors.white, borderRadius: BorderRadius.circular(16)),
                    child: QrImageView(data: _generatedQr!, size: 160),
                  ),
                  const SizedBox(height: 8),
                  Text(_generatedQr!, style: const TextStyle(fontWeight: FontWeight.w800, letterSpacing: 1.2)),
                ],
              ],
            ),
          ),
        ),
      ],
    );
  }

  // ---- MANAGER QUICK ACTION BOTTOM SHEETS ----
  void _openManagerQuickActions() {
    showModalBottomSheet<void>(
      context: context,
      showDragHandle: true,
      shape: const RoundedRectangleBorder(borderRadius: BorderRadius.vertical(top: Radius.circular(24))),
      builder: (ctx) => SafeArea(
        child: Padding(
          padding: const EdgeInsets.fromLTRB(20, 4, 20, 20),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              ListTile(
                leading: const Icon(Icons.payments_rounded, color: SmColors.success),
                title: const Text('Hızlı Elle Tahsilat', style: TextStyle(fontWeight: FontWeight.w700)),
                onTap: () {
                  Navigator.pop(ctx);
                  _openQuickPaymentSheet('A-2', 'Zeynep Kaya');
                },
              ),
              ListTile(
                leading: const Icon(Icons.camera_alt_rounded, color: SmColors.warning),
                title: const Text('Fiş Çek & Harcama Ekle (veya Belgesiz)', style: TextStyle(fontWeight: FontWeight.w700)),
                onTap: () {
                  Navigator.pop(ctx);
                  final firstUndoc = ref.read(siteDataProvider).expenses.where((e) => !e.hasDocument).firstOrNull;
                  _pickAndUploadReceipt(firstUndoc?.id ?? 'e2');
                },
              ),
              ListTile(
                leading: const Icon(Icons.auto_awesome_rounded, color: SmColors.brandLight),
                title: const Text('Toplu Aidat / Demirbaş Dağıt (Sihirbaz)', style: TextStyle(fontWeight: FontWeight.w700)),
                onTap: () {
                  Navigator.pop(ctx);
                  showSmToast(context, 'Kuruş hassasiyetli aidat dağıtım sihirbazı açıldı.');
                },
              ),
            ],
          ),
        ),
      ),
    );
  }

  void _openQuickPaymentSheet(String unit, String resident) {
    showModalBottomSheet<void>(
      context: context,
      showDragHandle: true,
      isScrollControlled: true,
      shape: const RoundedRectangleBorder(borderRadius: BorderRadius.vertical(top: Radius.circular(24))),
      builder: (ctx) => Padding(
        padding: EdgeInsets.fromLTRB(20, 8, 20, MediaQuery.of(ctx).viewInsets.bottom + 24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Hızlı Tahsilat · $unit ($resident)', style: Theme.of(ctx).textTheme.titleLarge),
            const SizedBox(height: 14),
            const TextField(
              keyboardType: TextInputType.number,
              decoration: InputDecoration(labelText: 'Tutar (TL)', hintText: '1450'),
            ),
            const SizedBox(height: 16),
            FilledButton(
              onPressed: () {
                Navigator.pop(ctx);
                showSmToast(context, '$unit için tahsilat kaydedildi ve PDF makbuz oluşturuldu.', accent: SmColors.success);
              },
              child: const Text('Tahsilatı Kaydet'),
            ),
          ],
        ),
      ),
    );
  }
}
