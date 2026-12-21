// 19.12.2026: general assembly rules shared by the screens (kept free of Flutter so they are easy to test).

/// The quorum line as the web shows it; the land-share part only when shares were entered.
String quorumLine(Map<String, dynamic> quorum) {
  final people = quorum['peopleMet'] == true ? '✓' : '✗';
  final share = quorum['share'] == null ? '' : ' · arsa payı ${quorum['shareMet'] == true ? '✓' : '✗'}';
  return 'Toplantı yeter sayısı: kişi $people$share';
}

/// Every present attendee (in person or by proxy) starts as "yes".
Map<String, String> defaultVotes(List<dynamic> rows) => {
      for (final r in rows.cast<Map<String, dynamic>>())
        if ((r['presence'] as int? ?? 0) != 0) r['id'] as String: 'Yes',
    };

const voteNames = {1: 'Yes', 2: 'No', 3: 'Abstain'};
const voteNumbers = {'Yes': 1, 'No': 2, 'Abstain': 3};
const voteLabels = {'Yes': 'Kabul', 'No': 'Ret', 'Abstain': 'Çekimser'};

/// 21.12.2026: proxies standing for more owners than KMK md. 31 allows (the server reports them, nothing is blocked).
List<String> proxyWarningLines(Map attendance) => [
      for (final w in ((attendance['proxyWarnings'] as List?) ?? const []).cast<Map>())
        '${w['name']} ${w['count']} kat malikine vekâlet ediyor; bu sitede en fazla ${w['limit']} kişiye vekâlet edilebilir (KMK md. 31).',
    ];

String kindText(int kind) => kind == 2 ? 'Olağanüstü' : 'Olağan';

String statusText(int status) => switch (status) { 2 => 'Çağrı gönderildi', 3 => 'Toplantı yapıldı', 4 => 'Kararlar yayımlandı', _ => 'Taslak' };

/// "04.01.2027 19:00" in Turkey time (UTC+3 all year).
String meetingWhen(String? iso) {
  final d = iso == null ? null : DateTime.tryParse(iso);
  if (d == null) return iso ?? '';
  final t = d.toUtc().add(const Duration(hours: 3));
  String two(int n) => n.toString().padLeft(2, '0');
  return '${two(t.day)}.${two(t.month)}.${t.year} ${two(t.hour)}:${two(t.minute)}';
}
