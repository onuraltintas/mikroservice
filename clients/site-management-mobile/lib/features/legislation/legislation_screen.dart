import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:share_plus/share_plus.dart';
import '../../core/config.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';
import 'legislation_logic.dart';

/// 21.12.2026: the legislation (mevzuat) screen: the condominium law by section, searchable ("vekalet", "yeter sayı"),
/// with article jumps ("31", "md 31", "ek 1"). The text is kept on the phone, so it opens without internet too.
class LegislationScreen extends ConsumerStatefulWidget {
  const LegislationScreen({super.key, this.article});
  final String? article;

  @override
  ConsumerState<LegislationScreen> createState() => _LegislationScreenState();
}

class _LegislationScreenState extends ConsumerState<LegislationScreen> {
  late final _q = TextEditingController(text: widget.article ?? '');
  int? _section;

  @override
  void dispose() {
    _q.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Mevzuat')),
      body: CachedLoader<Map>(
        cacheKey: 'legislation-${api.propertyId}',
        load: () async {
          final list = (await api.get(api.p('/legislation')) as List).cast<Map>();
          if (list.isEmpty) return const {};
          return await api.get(api.p('/legislation/${list.first['id']}')) as Map;
        },
        builder: (context, doc, reload) {
          if (doc['sections'] == null) {
            return EmptyView(icon: Icons.menu_book_rounded, title: 'Henüz mevzuat eklenmemiş', accent: Accent.report(context));
          }
          return RefreshIndicator(onRefresh: reload, child: _body(context, doc));
        },
      ),
    );
  }

  Widget _body(BuildContext context, Map doc) {
    final query = _q.text;
    final key = articleKeyFromQuery(query);
    final jump = key == null ? null : allArticles(doc).where((e) => e.$2['key'] == key).firstOrNull;
    final hits = query.trim().isEmpty || jump != null ? const <Hit>[] : searchArticles(doc, query);
    final terms = jump != null ? const <String>[] : searchTerms(query);
    final sections = (doc['sections'] as List).cast<Map>();

    final items = <Widget>[];
    if (query.trim().isEmpty) {
      for (var i = 0; i < sections.length; i++) {
        if (_section != null && _section != i) continue;
        final s = sections[i];
        items.add(Padding(padding: const EdgeInsets.fromLTRB(4, 16, 4, 8),
            child: Text(s['title'] as String, style: Theme.of(context).textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700))));
        for (final n in ((s['notes'] as List?) ?? const []).cast<String>()) {
          items.add(Padding(padding: const EdgeInsets.fromLTRB(4, 0, 4, 8), child: Text('Not: $n', style: Theme.of(context).textTheme.bodySmall)));
        }
        for (final a in (s['articles'] as List).cast<Map>()) {
          items.add(_ArticleCard(a.cast<String, dynamic>(), terms: const []));
        }
      }
    } else if (jump != null) {
      items.add(Padding(padding: const EdgeInsets.fromLTRB(4, 8, 4, 4), child: Text(jump.$1, style: Theme.of(context).textTheme.bodySmall)));
      items.add(_ArticleCard(jump.$2, terms: const []));
    } else if (hits.isEmpty) {
      items.add(const Padding(padding: EdgeInsets.only(top: 24), child: EmptyView(icon: Icons.search_off_rounded, title: 'Sonuç yok',
          text: 'Başka bir kelime ya da madde numarası deneyin.')));
    } else {
      for (final h in hits) {
        items.add(Padding(padding: const EdgeInsets.fromLTRB(4, 12, 4, 4), child: Text(h.section, style: Theme.of(context).textTheme.bodySmall)));
        items.add(_ArticleCard(h.article, terms: terms));
      }
    }
    items.add(Padding(
      padding: const EdgeInsets.fromLTRB(4, 16, 4, 24),
      child: Text('Kaynak: mevzuat.gov.tr · ${doc['officialGazette'] ?? ''} · Metin tarihi ${_date(doc['retrievedAt'] as String?)}. '
          'Bu metin bilgi amaçlıdır; resmî ve güncel metin için kaynağa bakın.', style: Theme.of(context).textTheme.bodySmall),
    ));

    return ListView(padding: const EdgeInsets.fromLTRB(12, 12, 12, 0), children: [
      Text('${doc['title']}${doc['number'] != null ? ' (${doc['number']} sayılı)' : ''}', style: Theme.of(context).textTheme.titleLarge),
      const SizedBox(height: 12),
      TextField(
        controller: _q,
        textInputAction: TextInputAction.search,
        decoration: InputDecoration(
          prefixIcon: const Icon(Icons.search_rounded),
          hintText: 'Kelime ya da madde: vekalet, 31, ek 1',
          suffixIcon: query.isEmpty ? null : IconButton(tooltip: 'Temizle', icon: const Icon(Icons.close_rounded), onPressed: () => setState(_q.clear)),
        ),
        onChanged: (_) => setState(() {}),
      ),
      const SizedBox(height: 8),
      if (query.trim().isEmpty)
        DropdownButtonFormField<int?>(
          value: _section,
          isExpanded: true,
          decoration: const InputDecoration(labelText: 'Bölüm'),
          items: [
            const DropdownMenuItem(value: null, child: Text('Tüm bölümler')),
            for (var i = 0; i < sections.length; i++)
              DropdownMenuItem(value: i, child: Text(sections[i]['title'] as String, overflow: TextOverflow.ellipsis)),
          ],
          onChanged: (v) => setState(() => _section = v),
        )
      else
        Text(jump != null ? '${jump.$2['label']} gösteriliyor.' : '${hits.length} maddede bulundu.', style: Theme.of(context).textTheme.bodyMedium),
      ...items,
    ]);
  }

  static String _date(String? iso) => iso == null ? '' : iso.split('-').reversed.join('.');
}

class _ArticleCard extends StatelessWidget {
  const _ArticleCard(this.a, {required this.terms});
  final Article a;
  final List<String> terms;

  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context).textTheme;
    final mark = TextStyle(backgroundColor: Colors.yellow.withValues(alpha: .55), color: Colors.black);
    final heading = a['heading'] as String? ?? '';
    return Card(
      margin: const EdgeInsets.only(bottom: 10),
      child: Padding(
        padding: const EdgeInsets.fromLTRB(14, 10, 6, 12),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(a['label'] as String, style: t.titleSmall?.copyWith(fontWeight: FontWeight.w700)),
              if (heading.isNotEmpty) Text(heading, style: t.bodySmall),
            ])),
            IconButton(tooltip: 'Paylaş', icon: const Icon(Icons.share_rounded, size: 20), onPressed: () => _share()),
          ]),
          for (final p in (a['paragraphs'] as List).cast<String>())
            Padding(
              padding: const EdgeInsets.only(top: 8, right: 8),
              child: Text.rich(TextSpan(style: t.bodyMedium?.copyWith(height: 1.45), children: [
                for (final part in highlightParts(p, terms)) TextSpan(text: part.text, style: part.hit ? mark : null),
              ])),
            ),
          for (final n in ((a['notes'] as List?) ?? const []).cast<String>())
            Padding(padding: const EdgeInsets.only(top: 8, right: 8), child: Text('Dipnot: $n', style: t.bodySmall)),
        ]),
      ),
    );
  }

  void _share() {
    final url = '${AppConfig.webBaseUrl}/panel/mevzuat?madde=${Uri.encodeQueryComponent(a['key'] as String)}';
    final heading = (a['heading'] as String?) ?? '';
    Share.share('Kat Mülkiyeti Kanunu ${a['label']}${heading.isEmpty ? '' : ' – $heading'}\n\n'
        '${(a['paragraphs'] as List).join('\n\n')}\n\n$url');
  }
}
