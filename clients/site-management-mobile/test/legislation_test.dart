import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/app/shell.dart';
import 'package:site_management_mobile/core/session.dart';
import 'package:site_management_mobile/features/legislation/legislation_logic.dart';

SessionState _s(List<int> roles) => SessionState(
      ready: true, token: 't', profile: const {'fullName': 'Ayşe Yılmaz', 'isProfileCompleted': true},
      sites: [SiteRef('s1', 'Çınar Sitesi', roles, 40)], siteId: 's1');

const _doc = {
  'sections': [
    {'title': 'Beşinci Bölüm · Anagayrimenkulün Yönetimi', 'articles': [
      {'key': '30', 'label': 'Madde 30', 'heading': 'II - Yeter sayı', 'paragraphs': ['Kurul, yarısından fazlasıyla toplanır.']},
      {'key': '31', 'label': 'Madde 31', 'heading': 'III - Oya katılma', 'paragraphs': ['Bir kişi, en fazla iki kişiye vekâlet edebilir.']},
    ]},
    {'title': 'Ek Maddeler', 'articles': [
      {'key': 'ek-1', 'label': 'Ek Madde 1', 'heading': 'Görevli mahkeme', 'paragraphs': ['Sulh mahkemelerinde çözümlenir.'], 'notes': ['Dipnot vekalet']},
    ]},
  ],
};

/// 21.12.2026: the legislation (mevzuat) screen: Turkish-folded search and article jumps.
void main() {
  test('letters fold one to one so a match keeps its place', () {
    expect(fold('Vekâlet İŞLEMİ ığüşöç'), 'vekalet islemi igusoc');
    expect(fold('Vekâlet').length, 'Vekâlet'.length);
  });

  test('an article number, with or without "md", jumps to that article', () {
    expect(articleKeyFromQuery('31'), '31');
    expect(articleKeyFromQuery('md 31'), '31');
    expect(articleKeyFromQuery('Md. 31'), '31');
    expect(articleKeyFromQuery('Madde 31'), '31');
    expect(articleKeyFromQuery('ek 1'), 'ek-1');
    expect(articleKeyFromQuery('Ek Madde 1'), 'ek-1');
    expect(articleKeyFromQuery('geçici 2'), 'gecici-2');
    expect(articleKeyFromQuery('vekalet'), isNull);
    expect(articleKeyFromQuery(''), isNull);
  });

  test('a word search finds every article holding all the words, accents ignored', () {
    expect(searchArticles(_doc, 'vekalet').map((h) => h.article['key']), ['31', 'ek-1']);
    expect(searchArticles(_doc, 'yeter sayi').map((h) => h.article['key']), ['30']);
    expect(searchArticles(_doc, 'yeter vekalet'), isEmpty);
    expect(searchArticles(_doc, 'a'), isEmpty);
    expect(searchArticles(_doc, 'mahkeme').single.section, 'Ek Maddeler');
  });

  test('the matching words are marked', () {
    final parts = highlightParts('Vekâlet verir, vekalet alır', ['vekalet']);
    expect(parts.map((p) => (p.text, p.hit)).toList(), [('Vekâlet', true), (' verir, ', false), ('vekalet', true), (' alır', false)]);
    expect(highlightParts('metin', []).single.text, 'metin');
  });

  test('everyone in the site finds the legislation in "Daha fazla"', () {
    for (final roles in [[1], [4], [5], [3], [6]]) {
      final paths = moreFor(_s(roles)).expand((s) => s.$2).map((i) => i.path);
      expect(paths, contains('/mevzuat'), reason: 'roles $roles');
    }
    expect(builtRoutes, contains('/mevzuat'));
  });
}
