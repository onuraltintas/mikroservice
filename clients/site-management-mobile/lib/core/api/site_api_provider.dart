import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../auth/session_provider.dart';

class SmExpenseItem {
  const SmExpenseItem({
    required this.id,
    required this.title,
    required this.category,
    required this.date,
    required this.amountTl,
    required this.hasDocument,
  });

  final String id;
  final String title;
  final String category;
  final String date;
  final double amountTl;
  final bool hasDocument;

  SmExpenseItem copyWith({bool? hasDocument}) => SmExpenseItem(
        id: id,
        title: title,
        category: category,
        date: date,
        amountTl: amountTl,
        hasDocument: hasDocument ?? this.hasDocument,
      );
}

class SmJoinRequestItem {
  const SmJoinRequestItem({
    required this.id,
    required this.fullName,
    required this.unitNumber,
    required this.blockName,
    required this.roleLabel,
    required this.status,
  });

  final String id;
  final String fullName;
  final String unitNumber;
  final String blockName;
  final String roleLabel;
  final int status; // 1 Pending, 2 Approved, 3 Rejected

  SmJoinRequestItem copyWith({int? status}) => SmJoinRequestItem(
        id: id,
        fullName: fullName,
        unitNumber: unitNumber,
        blockName: blockName,
        roleLabel: roleLabel,
        status: status ?? this.status,
      );
}

class SmPropertyDashboardData {
  const SmPropertyDashboardData({
    required this.cashAndBankTl,
    required this.collectionRatePercent,
    required this.overdueTl,
    required this.documentedCount,
    required this.undocumentedCount,
    required this.expenses,
    required this.joinRequests,
    this.isLive = false,
  });

  final double cashAndBankTl;
  final double collectionRatePercent;
  final double overdueTl;
  final int documentedCount;
  final int undocumentedCount;
  final List<SmExpenseItem> expenses;
  final List<SmJoinRequestItem> joinRequests;
  final bool isLive;

  SmPropertyDashboardData copyWith({
    List<SmExpenseItem>? expenses,
    List<SmJoinRequestItem>? joinRequests,
    int? documentedCount,
    int? undocumentedCount,
  }) =>
      SmPropertyDashboardData(
        cashAndBankTl: cashAndBankTl,
        collectionRatePercent: collectionRatePercent,
        overdueTl: overdueTl,
        documentedCount: documentedCount ?? this.documentedCount,
        undocumentedCount: undocumentedCount ?? this.undocumentedCount,
        expenses: expenses ?? this.expenses,
        joinRequests: joinRequests ?? this.joinRequests,
        isLive: isLive,
      );

  static const demo = SmPropertyDashboardData(
    cashAndBankTl: 184650,
    collectionRatePercent: 88,
    overdueTl: 11600,
    documentedCount: 18,
    undocumentedCount: 1,
    expenses: [
      SmExpenseItem(id: 'e1', title: 'BEDAŞ Ortak Alan Elektrik', category: 'Elektrik', date: '2026-11-24', amountTl: 8420, hasDocument: true),
      SmExpenseItem(id: 'e2', title: 'Bahçe Sulama Hortumu & Vana', category: 'Bahçe & Peyzaj', date: '2026-11-22', amountTl: 650, hasDocument: false),
      SmExpenseItem(id: 'e3', title: 'Aylık Asansör Bakımı', category: 'Asansör', date: '2026-11-18', amountTl: 4200, hasDocument: true),
    ],
    joinRequests: [
      SmJoinRequestItem(id: 'jr1', fullName: 'Selin Arslan', unitNumber: '8', blockName: 'A Blok', roleLabel: 'Kiracı', status: 1),
    ],
  );
}

class SiteDataNotifier extends StateNotifier<SmPropertyDashboardData> {
  SiteDataNotifier(this._dio, this._propertyId) : super(SmPropertyDashboardData.demo) {
    if (_propertyId != null && _propertyId.isNotEmpty) {
      refresh();
    }
  }

  final Dio _dio;
  final String? _propertyId;

  Future<void> refresh() async {
    final propId = _propertyId;
    if (propId == null || propId.isEmpty) return;
    try {
      final summaryRes = await _dio.get<Map<String, dynamic>>('/api/site-management/v1/properties/$propId/finance/summary');
      final expRes = await _dio.get<List<dynamic>>('/api/site-management/v1/properties/$propId/expenses');
      final jrRes = await _dio.get<List<dynamic>>('/api/site-management/v1/properties/$propId/join-requests');

      final s = summaryRes.data ?? {};
      final expenses = (expRes.data ?? []).map((raw) {
        final m = raw as Map<String, dynamic>;
        return SmExpenseItem(
          id: (m['id'] ?? '').toString(),
          title: (m['title'] ?? '').toString(),
          category: (m['category'] ?? '').toString(),
          date: (m['expenseDate'] ?? '').toString(),
          amountTl: ((m['amountMinorUnits'] as num?) ?? 0) / 100.0,
          hasDocument: m['hasDocument'] == true,
        );
      }).toList();

      final joinRequests = (jrRes.data ?? []).map((raw) {
        final m = raw as Map<String, dynamic>;
        return SmJoinRequestItem(
          id: (m['id'] ?? '').toString(),
          fullName: (m['fullName'] ?? '').toString(),
          unitNumber: (m['unitNumber'] ?? '').toString(),
          blockName: (m['blockName'] ?? '').toString(),
          roleLabel: m['requestedRole'] == 4 ? 'Mülk Sahibi' : 'Kiracı',
          status: (m['status'] as int?) ?? 1,
        );
      }).toList();

      state = SmPropertyDashboardData(
        cashAndBankTl: ((s['totalCashAndBankMinorUnits'] as num?) ?? 18465000) / 100.0,
        collectionRatePercent: ((s['collectionRatePercent'] as num?) ?? 88).toDouble(),
        overdueTl: ((s['totalOverdueMinorUnits'] as num?) ?? 1160000) / 100.0,
        documentedCount: (s['documentedExpenseCount'] as int?) ?? expenses.where((e) => e.hasDocument).length,
        undocumentedCount: (s['undocumentedExpenseCount'] as int?) ?? expenses.where((e) => !e.hasDocument).length,
        expenses: expenses.isEmpty ? state.expenses : expenses,
        joinRequests: joinRequests.isEmpty ? state.joinRequests : joinRequests,
        isLive: true,
      );
    } catch (_) {
      // Çevrimdışı / önizleme modunda demo verisini koru
    }
  }

  Future<void> reviewJoinRequest(String requestId, bool approve) async {
    final propId = _propertyId;
    if (propId != null && propId.isNotEmpty && !requestId.startsWith('jr')) {
      try {
        await _dio.post('/api/site-management/v1/properties/$propId/join-requests/$requestId/review', data: {
          'approve': approve,
        });
      } catch (_) {}
    }
    state = state.copyWith(
      joinRequests: state.joinRequests
          .map((r) => r.id == requestId ? r.copyWith(status: approve ? 2 : 3) : r)
          .toList(),
    );
  }

  Future<bool> uploadReceiptAttachment(String expenseId, String filePath, String fileName) async {
    final propId = _propertyId;
    if (propId != null && propId.isNotEmpty && expenseId.length > 8) {
      try {
        final form = FormData.fromMap({
          'file': await MultipartFile.fromFile(filePath, filename: fileName),
        });
        await _dio.post('/api/site-management/v1/properties/$propId/expenses/$expenseId/attachments', data: form);
      } catch (_) {}
    }
    final updated = state.expenses.map((e) => e.id == expenseId ? e.copyWith(hasDocument: true) : e).toList();
    state = state.copyWith(
      expenses: updated,
      documentedCount: updated.where((e) => e.hasDocument).length,
      undocumentedCount: updated.where((e) => !e.hasDocument).length,
    );
    return true;
  }
}

final StateNotifierProvider<SiteDataNotifier, SmPropertyDashboardData> siteDataProvider =
    StateNotifierProvider<SiteDataNotifier, SmPropertyDashboardData>((ref) {
  final dio = ref.watch(dioProvider);
  final propId = ref.watch(sessionProvider.select((s) => s.activePropertyId));
  return SiteDataNotifier(dio, propId);
});
