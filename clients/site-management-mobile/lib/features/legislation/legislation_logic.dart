/// 21.12.2026: search in a law text. Letters are folded one to one (ı→i, ş→s, â→a, upper→lower), so "vekalet" finds
/// "vekâlet" and a match's position in the folded text is its position in the original text.
const _fold = {
  'ı': 'i', 'İ': 'i', 'I': 'i', 'ş': 's', 'Ş': 's', 'ğ': 'g', 'Ğ': 'g', 'ç': 'c', 'Ç': 'c', 'ö': 'o', 'Ö': 'o', 'ü': 'u', 'Ü': 'u',
  'â': 'a', 'Â': 'a', 'î': 'i', 'Î': 'i', 'û': 'u', 'Û': 'u',
};

String fold(String text) {
  final out = StringBuffer();
  for (var i = 0; i < text.length; i++) {
    final ch = text[i];
    final f = _fold[ch] ?? ch.toLowerCase();
    out.write(f.length == 1 ? f : ch);
  }
  return out.toString();
}

/// "31", "md 31", "madde 31", "ek 1", "ek madde 1", "geçici 2" → the article key; anything else → null.
String? articleKeyFromQuery(String query) {
  final q = fold(query.trim()).replaceAll('.', ' ').replaceAll(RegExp(r'\s+'), ' ');
  final m = RegExp(r'^(?:(ek|gecici) )?(?:(?:md|madde) )?(\d+(?:/[a-z])?)$').firstMatch(q);
  if (m == null) return null;
  final num = m.group(2)!.replaceAll('/', '');
  return switch (m.group(1)) { 'ek' => 'ek-$num', 'gecici' => 'gecici-$num', _ => num };
}

List<String> searchTerms(String query) => fold(query)
    .split(RegExp(r'\s+'))
    .map((t) => t.replaceAll(RegExp(r'^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$', unicode: true), ''))
    .where((t) => t.length >= 2)
    .toList();

typedef Article = Map<String, dynamic>;

class Hit {
  const Hit(this.article, this.section);
  final Article article;
  final String section;
}

Iterable<(String, Article)> allArticles(Map doc) sync* {
  for (final s in (doc['sections'] as List).cast<Map>()) {
    for (final a in (s['articles'] as List).cast<Map>()) {
      yield (s['title'] as String, a.cast<String, dynamic>());
    }
  }
}

/// Articles holding every term (in the label, heading, text or notes), in law order.
List<Hit> searchArticles(Map doc, String query) {
  final terms = searchTerms(query);
  if (terms.isEmpty) return const [];
  return [
    for (final (section, a) in allArticles(doc))
      if (terms.every(fold([a['label'], a['heading'], ...(a['paragraphs'] as List), ...((a['notes'] as List?) ?? const [])].join('\n')).contains))
        Hit(a, section),
  ];
}

class Part {
  const Part(this.text, this.hit);
  final String text;
  final bool hit;
}

/// Splits a text into plain and matching parts for highlighting.
List<Part> highlightParts(String text, List<String> terms) {
  if (terms.isEmpty) return [Part(text, false)];
  final folded = fold(text);
  final marks = List<bool>.filled(text.length, false);
  for (final t in terms) {
    var i = folded.indexOf(t);
    while (i >= 0) {
      marks.fillRange(i, i + t.length, true);
      i = folded.indexOf(t, i + t.length);
    }
  }
  final parts = <Part>[];
  var start = 0;
  for (var i = 1; i <= text.length; i++) {
    if (i == text.length || marks[i] != marks[start]) {
      parts.add(Part(text.substring(start, i), marks[start]));
      start = i;
    }
  }
  return parts;
}
