// Sample answers for the screen tests (fictional people and amounts).
import 'dart:convert';
import 'dart:io';

const _now = '2026-12-14T09:30:00Z';

// 21.12.2026: the real law text the server embeds.
final _law = jsonDecode(File('../../services/site-management-service/SiteManagement.API/Content/legislation/kmk-634.json').readAsStringSync());

Map<String, dynamic> _charge(String id, String desc, String period, String due, int amount, int paid, int status, {String color = '#0F766E', String debtor = 'Ayşe Yılmaz'}) => {
      'id': id, 'batchId': 'b1', 'unitId': 'u1', 'blockName': 'A Blok', 'unitNumber': '12', 'occupancyId': 'o1', 'debtorRole': 2, 'debtorName': debtor,
      'chargeTypeId': 'ct1', 'chargeTypeName': 'Aidat', 'chargeTypeColor': color, 'period': period, 'description': desc,
      'amountMinorUnits': amount, 'paidMinorUnits': paid, 'remainingMinorUnits': amount - paid, 'dueDate': due, 'status': status, 'isLateFee': false,
    };

final _charges = [
  _charge('c1', 'Aidat Aralık 2026', '2026-12', '2026-12-20', 150000, 0, 1),
  _charge('c2', 'Isınma Kasım 2026', '2026-11', '2026-11-25', 82050, 0, 1, color: '#EA580C'),
  _charge('c3', 'Aidat Kasım 2026', '2026-11', '2026-11-20', 150000, 150000, 3),
];

final _balances = [
  {'unitId': 'u1', 'blockName': 'A Blok', 'unitNumber': '12', 'primaryResidentName': 'Ayşe Yılmaz', 'totalAssessedMinorUnits': 0, 'totalPaidMinorUnits': 0, 'balanceMinorUnits': 232050, 'maxOverdueDays': 19, 'agingBucket': '0–30 Gün'},
  {'unitId': 'u2', 'blockName': 'A Blok', 'unitNumber': '3', 'primaryResidentName': 'Mehmet Demir', 'totalAssessedMinorUnits': 0, 'totalPaidMinorUnits': 0, 'balanceMinorUnits': 615000, 'maxOverdueDays': 96, 'agingBucket': '90+ Gün'},
  {'unitId': 'u3', 'blockName': 'B Blok', 'unitNumber': '7', 'primaryResidentName': 'Elif Kaya', 'totalAssessedMinorUnits': 0, 'totalPaidMinorUnits': 0, 'balanceMinorUnits': 150000, 'maxOverdueDays': 0, 'agingBucket': 'Güncel'},
  {'unitId': 'u4', 'blockName': 'B Blok', 'unitNumber': '1', 'primaryResidentName': null, 'totalAssessedMinorUnits': 0, 'totalPaidMinorUnits': 0, 'balanceMinorUnits': 300000, 'maxOverdueDays': 49, 'agingBucket': '31–60 Gün'},
  {'unitId': 'u5', 'blockName': 'A Blok', 'unitNumber': '5', 'primaryResidentName': 'Can Öztürk', 'totalAssessedMinorUnits': 0, 'totalPaidMinorUnits': 0, 'balanceMinorUnits': 0, 'maxOverdueDays': 0, 'agingBucket': 'Güncel'},
];

final _tickets = <Map<String, dynamic>>[
    {'id': 't1', 'unitId': 'u1', 'category': 'Arıza', 'title': 'Mutfak musluğu damlatıyor', 'description': 'İki gündür damlatıyor.', 'hasPhotoAttachment': true, 'status': 2, 'managerNote': null, 'createdAtUtc': '2026-12-12T10:00:00Z', 'updatedAtUtc': _now},
    {'id': 't2', 'unitId': null, 'category': 'Asansör', 'title': 'B Blok asansörü sesli çalışıyor', 'description': 'Özellikle 3. katta.', 'hasPhotoAttachment': false, 'status': 1, 'managerNote': null, 'createdAtUtc': '2026-12-13T18:00:00Z', 'updatedAtUtc': '2026-12-13T18:00:00Z'},
    {'id': 't3', 'unitId': null, 'category': 'Bahçe', 'title': 'Bahçe aydınlatması', 'description': 'Lamba yanmıyor.', 'hasPhotoAttachment': false, 'status': 3, 'managerNote': 'Lamba değişti.', 'createdAtUtc': '2026-12-01T18:00:00Z', 'updatedAtUtc': '2026-12-03T18:00:00Z'},
];

dynamic answer(String path, Map<String, dynamic> q) {
  if (path.startsWith('/api/notifications/inbox')) return {'items': [], 'unreadCount': 3};
  const base = '/api/site-management/v1/properties/s1';
  if (!path.startsWith(base)) return null;
  final p = path.substring(base.length);
  return switch (p) {
    '/legislation' => [{'id': 'kmk-634', 'kind': 'law', 'title': 'Kat Mülkiyeti Kanunu', 'number': '634', 'retrievedAt': '2026-12-21', 'articleCount': 89}],
    '/legislation/kmk-634' => _law,
    '/me/charges' => [{'unitId': 'u1', 'charges': _charges, 'openMinorUnits': 232050, 'overdueMinorUnits': 82050, 'creditMinorUnits': 0}],
    '/announcements' => [
      {'id': 'a1', 'title': 'Su kesintisi', 'content': 'Perşembe 10:00-14:00 arası depo temizliği nedeniyle su kesilecek.', 'isPinned': true, 'createdAtUtc': _now},
      {'id': 'a2', 'title': 'Olağan genel kurul', 'content': '25 Ocak Pazar 14:00, sosyal tesis.', 'isPinned': false, 'createdAtUtc': '2026-12-10T08:00:00Z'},
    ],
    '/payment-info' => {
      'cardPaymentEnabled': true,
      'accounts': [{'id': 'f1', 'name': 'Site hesabı', 'bankName': 'Ziraat Bankası', 'iban': 'TR12 0001 0000 0000 0000 0000 01', 'accountHolderName': 'Çınar Sitesi Yönetimi'}],
      'units': [{'unitId': 'u1', 'blockName': 'A Blok', 'unitNumber': '12', 'paymentReference': 'CS-A12'}],
    },
    '/payment-notices' => [
      {'id': 'n1', 'unitId': 'u2', 'blockName': 'A Blok', 'unitNumber': '3', 'senderName': 'Mehmet Demir', 'transferDate': '2026-12-12', 'amountMinorUnits': 300000,
        'note': 'Kasım ve Aralık aidatı', 'hasReceipt': true, 'status': 1},
    ],
    '/me/payments' => [
      {'id': 'p1', 'unitId': 'u1', 'unit': 'A Blok / 12', 'date': '2026-11-18', 'amountMinorUnits': 150000, 'method': 4, 'receiptNumber': '2026-000412', 'description': 'Kart', 'reversed': false,
        'lines': [{'description': 'Aidat Kasım 2026', 'period': '2026-11', 'amountMinorUnits': 150000}]},
      {'id': 'p2', 'unitId': 'u1', 'unit': 'A Blok / 12', 'date': '2026-10-15', 'amountMinorUnits': 232050, 'method': 2, 'receiptNumber': '2026-000377', 'description': 'Havale', 'reversed': false,
        'lines': [{'description': 'Aidat Ekim 2026', 'period': '2026-10', 'amountMinorUnits': 150000}, {'description': 'Isınma Ekim 2026', 'period': '2026-10', 'amountMinorUnits': 82050}]},
    ],
    // The tab filters on the server (18.12.2026): "open" is waiting or in progress, "done" resolved or closed.
    '/tickets' => _tickets.where((t) => switch (q['state']) { 'open' => (t['status'] as int) <= 2, 'done' => (t['status'] as int) > 2, _ => true }).toList(),
    '/tickets/t1/thread' => {
      'ticket': {'id': 't1', 'unitId': 'u1', 'category': 'Arıza', 'title': 'Mutfak musluğu damlatıyor', 'description': 'İki gündür damlatıyor, conta olabilir.', 'hasPhotoAttachment': false, 'status': 2, 'managerNote': null, 'createdAtUtc': '2026-12-12T10:00:00Z', 'updatedAtUtc': _now},
      'unit': 'A Blok / 12', 'openedBy': 'Ayşe Yılmaz', 'photos': [], 'canUpdateStatus': false,
      'comments': [
        {'id': 'm1', 'authorName': 'Site yönetimi', 'fromManagement': true, 'mine': false, 'body': 'Yarın 10:00 gibi tesisatçı gelecek.', 'createdAtUtc': '2026-12-13T09:00:00Z'},
        {'id': 'm2', 'authorName': 'Ayşe Yılmaz', 'fromManagement': false, 'mine': true, 'body': 'Teşekkürler, evde olacağım.', 'createdAtUtc': '2026-12-13T09:20:00Z'},
      ],
    },
    '/finance/summary' => {'totalCashAndBankMinorUnits': 18452000, 'totalCollectedMinorUnits': 93480000, 'totalOpenMinorUnits': 1297050, 'collectionRatePercent': 87, 'totalOverdueMinorUnits': 1147050, 'totalExpenseMinorUnits': 4230000},
    '/reports/unit-balances' => _balances,
    '/debtors' => [
      {'key': 'k1', 'name': 'Ayşe Yılmaz', 'units': ['A Blok / 12'], 'unitIds': ['u1'], 'chargeCount': 2, 'openMinorUnits': 232050, 'creditMinorUnits': 0, 'fileName': 'Ayşe Yılmaz.xlsx'},
      {'key': 'k2', 'name': 'Mehmet Demir', 'units': ['A Blok / 3', 'B Blok / 11'], 'unitIds': ['u2'], 'chargeCount': 5, 'openMinorUnits': 615000, 'creditMinorUnits': 40000, 'fileName': 'Mehmet Demir.xlsx'},
      {'key': 'k3', 'name': 'Elif Kaya', 'units': ['B Blok / 7'], 'unitIds': ['u3'], 'chargeCount': 1, 'openMinorUnits': 150000, 'creditMinorUnits': 0, 'fileName': 'Elif Kaya.xlsx'},
    ],
    '/accounts' => [{'id': 'f1', 'name': 'Çınar Sitesi Yönetimi Ziraat hesabı', 'accountType': 2, 'isActive': true, 'iban': 'TR12 0001 0000 0000 0000 0000 01'}],
    '/broadcasts/preview' => {'recipientCount': 3, 'smsAllowed': false, 'smsRecipientCount': 0, 'smsRemaining': 0, 'contactCount': 38},
    '/units/u1/account' => {'unitId': 'u1', 'charges': _charges, 'openMinorUnits': 232050, 'overdueMinorUnits': 82050, 'creditMinorUnits': 0},
    '/units/u1/residents' => [
      {'id': 'o1', 'role': 2, 'fullName': 'Ayşe Yılmaz', 'phoneNumber': '05321112233', 'email': null, 'startDate': '2025-09-01', 'endDate': null, 'isActive': true, 'hasAccount': true,
        'chargedMinorUnits': 2382050, 'paidMinorUnits': 2150000, 'openMinorUnits': 232050, 'overdueMinorUnits': 82050, 'noContact': false},
      {'id': 'o2', 'role': 1, 'fullName': 'Hasan Çelik', 'phoneNumber': '05447778899', 'email': null, 'startDate': '2019-05-01', 'endDate': null, 'isActive': true, 'hasAccount': false,
        'chargedMinorUnits': 0, 'paidMinorUnits': 0, 'openMinorUnits': 0, 'overdueMinorUnits': 0, 'noContact': false},
    ],
    '/units/u1/messages' => [
      {'sentAtUtc': '2026-12-10T07:00:00Z', 'channel': 'sms', 'recipient': '0532***2233', 'category': 'hatirlatma', 'title': 'Ödeme hatırlatması', 'personName': 'Ayşe Yılmaz'},
    ],
    // Newest first, as the server sends them (18.12.2026).
    '/charge-batches' => [
      {'id': 'b2', 'kind': 1, 'status': 1, 'chargeTypeId': 'ct2', 'period': '2026-12', 'description': 'Isınma Aralık 2026', 'totalMinorUnits': 3938400, 'lineCount': 48, 'dueDate': '2026-12-25', 'createdAtUtc': '2026-12-14T08:00:00Z', 'publishedAtUtc': null},
      {'id': 'b1', 'kind': 1, 'status': 2, 'chargeTypeId': 'ct1', 'period': '2026-12', 'description': 'Aidat Aralık 2026', 'totalMinorUnits': 7200000, 'lineCount': 48, 'dueDate': '2026-12-20', 'createdAtUtc': '2026-12-01T08:00:00Z', 'publishedAtUtc': '2026-12-01T08:05:00Z'},
    ],
    '/charge-types' => [
      {'id': 'ct1', 'code': 'AIDAT', 'name': 'Aidat', 'color': '#0F766E', 'assignment': 1, 'tenantSharePercent': 100, 'lateFeeApplies': true, 'cardPayable': true, 'isSystem': true, 'isActive': true, 'sortOrder': 1},
      {'id': 'ct2', 'code': 'ISINMA', 'name': 'Isınma', 'color': '#EA580C', 'assignment': 1, 'tenantSharePercent': 100, 'lateFeeApplies': true, 'cardPayable': true, 'isSystem': false, 'isActive': true, 'sortOrder': 2},
    ],
    '/expenses' => [
      {'id': 'e1', 'financialAccountId': 'f1', 'category': 'Elektrik', 'title': 'Ortak alan elektriği Kasım', 'vendorName': 'Enerjisa', 'amountMinorUnits': 845000, 'expenseDate': '2026-12-05', 'hasDocument': true, 'noDocumentReason': null, 'createdAtUtc': _now},
      {'id': 'e2', 'financialAccountId': 'f1', 'category': 'Temizlik', 'title': 'Temizlik malzemesi', 'vendorName': null, 'amountMinorUnits': 125000, 'expenseDate': '2026-12-08', 'hasDocument': false, 'noDocumentReason': 'Fiş kayboldu', 'createdAtUtc': _now},
    ],
    '/reports/income-expense' => {
      'from': '2026-12-01', 'to': '2026-12-31',
      'accrued': [{'key': 'AIDAT', 'label': 'Aidat', 'amountMinorUnits': 7200000, 'count': 48}, {'key': 'ISINMA', 'label': 'Isınma', 'amountMinorUnits': 3938400, 'count': 48}], 'totalAccruedMinorUnits': 11138400,
      'collected': [{'key': '4', 'label': 'Kart', 'amountMinorUnits': 2400000, 'count': 16}, {'key': '2', 'label': 'Havale', 'amountMinorUnits': 5100000, 'count': 31}], 'totalCollectedMinorUnits': 7500000,
      'expenses': [{'key': 'Elektrik', 'label': 'Elektrik', 'amountMinorUnits': 845000, 'count': 1}, {'key': 'Temizlik', 'label': 'Temizlik', 'amountMinorUnits': 125000, 'count': 1}], 'totalExpenseMinorUnits': 970000,
      'netCashMinorUnits': 6530000,
      'accounts': [{'accountId': 'f1', 'name': 'Site hesabı', 'iban': null, 'openingMinorUnits': 11922000, 'inMinorUnits': 7500000, 'outMinorUnits': 970000, 'closingMinorUnits': 18452000}],
    },
    '/members' => {
      'members': [
        {'membershipId': 'm1', 'identityUserId': 'x1', 'fullName': 'Ayşe Yılmaz', 'email': 'ayse@example.com', 'phoneNumber': '05321112233', 'role': 5, 'createdAtUtc': _now},
        {'membershipId': 'm2', 'identityUserId': 'x2', 'fullName': 'Burak Aslan', 'email': 'burak@example.com', 'phoneNumber': null, 'role': 1, 'createdAtUtc': _now},
        {'membershipId': 'm3', 'identityUserId': 'x3', 'fullName': 'Selin Koç', 'email': 'selin@example.com', 'phoneNumber': null, 'role': 3, 'createdAtUtc': _now},
      ],
      'pendingInvitations': [{'id': 'i1', 'propertyId': 's1', 'email': 'yeni.kiraci@example.com', 'role': 5, 'unitId': 'u4', 'inviteToken': 'x', 'expiresAtUtc': '2026-12-28T00:00:00Z', 'isAccepted': false, 'isRevoked': false}],
    },
    '/join-requests' => [
      {'id': 'j1', 'propertyId': 's1', 'propertyName': 'Çınar Sitesi', 'requesterIdentityUserId': 'x9', 'fullName': 'Deniz Arslan', 'email': null, 'phoneNumber': null, 'requestedRole': 4,
        'blockName': 'B Blok', 'unitNumber': '7', 'unitId': 'u3', 'note': 'Daireyi geçen ay satın aldım.', 'status': 1, 'createdAtUtc': _now},
    ],
    _ => null,
  };
}
