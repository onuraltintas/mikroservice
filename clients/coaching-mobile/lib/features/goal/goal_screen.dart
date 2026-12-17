import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/json.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';
import '../exams/exam_api.dart';
import '../plan/plan_api.dart';

class _NetTarget {
  const _NetTarget(this.code, this.name, this.target, this.latest);
  final String? code;
  final String name;
  final double target;
  final double? latest;
}

class _Goal {
  const _Goal(this.id, this.version, this.canEdit, this.name, this.detail, this.score, this.nets, this.mismatch);
  final String id;
  final int version;
  final bool canEdit, mismatch;
  final String? name, detail, score;
  final List<_NetTarget> nets;
}

/// The student's main goal. Net targets can be changed here; the school or programme is chosen on the web.
class GoalScreen extends ConsumerStatefulWidget {
  const GoalScreen({super.key});
  @override
  ConsumerState<GoalScreen> createState() => _GoalScreenState();
}

class _GoalScreenState extends ConsumerState<GoalScreen> {
  final _loader = GlobalKey<LoaderState<_Goal?>>();

  Future<_Goal?> _load() async {
    final api = ref.read(apiProvider);
    final id = asText(dataOf(await api.get('/api/coaching/study-planning/primary-goal'))['goalId']);
    if (id == null) return null;
    // The goal is still worth showing when the exams cannot be read.
    final exams = ExamApi(api).overviewRaw().then(ExamOverview.fromJson).onError((_, _) => const ExamOverview([], []));
    final names = ExamApi(api).profiles().onError((_, _) => const []);
    final j = dataOf(await api.get('/api/coaching/study-planning/goals/$id/target'));
    final overview = await exams, profiles = await names;
    final catalog = asMap(j['catalogTarget']), score = asMap(j['scoreTarget']);
    final points = asDouble(score?['targetScore']), max = asDouble(score?['maxScore']);
    return _Goal(id, asInt(j['version']) ?? 0, j['canEdit'] == true, asText(catalog?['name']), asText(catalog?['detail']),
        points == null ? null : max == null ? decimal(points) : '${decimal(points)} / ${decimal(max)}', [
          for (final n in asMaps(j['netTargets']))
            if (asDouble(n['targetNet']) case final target?)
              _NetTarget(asText(n['examCode']), profiles.where((p) => p.code == n['examCode']).firstOrNull?.name ?? asText(n['examCode']) ?? 'Deneme', target,
                  overview.trends.where((t) => t.code == n['examCode'] && t.points.isNotEmpty).firstOrNull?.points.last.$2),
        ], j['examMismatch'] == true);
  }

  Future<void> _edit(_Goal goal, _NetTarget net) async {
    final saved = await showDialog<bool>(context: context, builder: (_) => _NetDialog(goal, net));
    if (saved != true || !mounted) return;
    ref.read(studyRevisionProvider.notifier).state++;
    await _loader.currentState?.reload();
  }

  @override
  Widget build(BuildContext context) => SubPage(title: 'Hedefim', child: Loader<_Goal?>(key: _loader, load: _load, isEmpty: (g) => g == null,
      empty: const StateMessage(icon: Icons.flag_outlined, title: 'Henüz hedefin yok', text: 'Hedef okulunu ya da bölümünü web sitesinden seçebilirsin.'),
      builder: (context, goal) {
        final g = goal!, c = context.colors, text = Theme.of(context).textTheme;
        return ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
          Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text('Hedefin', style: TextStyle(color: c.brandText, fontWeight: FontWeight.w600)),
            const SizedBox(height: 4),
            Text(g.name ?? 'Okul ya da bölüm seçilmemiş', style: text.titleLarge),
            if (g.detail != null) Text(g.detail!, style: TextStyle(color: c.text2)),
            if (g.score != null) ...[const SizedBox(height: 10), Text('Hedef puan: ${g.score}', style: const TextStyle(fontWeight: FontWeight.w600))],
            if (g.mismatch) ...[const SizedBox(height: 10), Text('Bu hedef, çalışma ayarlarındaki sınavınla uyuşmuyor. Öğretmenine sor.', style: TextStyle(color: c.danger))],
          ])),
          for (final n in g.nets) ...[const SizedBox(height: 12), Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            Text(n.name, style: text.titleMedium),
            const SizedBox(height: 4),
            Text(n.latest == null ? 'Hedef ${decimal(n.target)} net. Henüz deneme sonucun yok.' : 'Hedef ${decimal(n.target)} net, son deneme ${decimal(n.latest!)} net', style: TextStyle(color: c.text2)),
            const SizedBox(height: 10),
            ExcludeSemantics(child: ClipRRect(borderRadius: BorderRadius.circular(radiusControl), child: LinearProgressIndicator(
                value: n.target <= 0 ? 0 : ((n.latest ?? 0) / n.target).clamp(0.0, 1.0), minHeight: 8, color: c.brand, backgroundColor: c.muted))),
            if (g.canEdit && n.code != null) Align(alignment: Alignment.centerLeft, child: TextButton(onPressed: () => _edit(g, n), child: const Text('Net hedefini değiştir'))),
          ]))],
          const SizedBox(height: 16),
          Text('Hedef okulunu ve bölümünü web sitesinden değiştirebilirsin.', style: TextStyle(color: c.text2)),
        ]);
      }));
}

class _NetDialog extends ConsumerStatefulWidget {
  const _NetDialog(this.goal, this.net);
  final _Goal goal;
  final _NetTarget net;
  @override
  ConsumerState<_NetDialog> createState() => _NetDialogState();
}

class _NetDialogState extends ConsumerState<_NetDialog> {
  late final _value = TextEditingController(text: decimal(widget.net.target));
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _value.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final net = parseDecimal(_value.text);
    if (net == null || net <= 0) return setState(() => _error = 'Sıfırdan büyük bir net yaz.');
    setState(() { _busy = true; _error = null; });
    try {
      await ref.read(apiProvider).put('/api/coaching/study-planning/goals/${widget.goal.id}/target/net',
          {'expectedVersion': widget.goal.version, 'examCode': widget.net.code, 'targetNet': net});
      if (mounted) Navigator.pop(context, true);
    } on ApiError catch (e) {
      if (!mounted) return;
      if (e.status == 409) {
        toast(context, 'Hedefin değişmiş. Güncel hali yüklendi.');
        Navigator.pop(context, true);
      } else {
        setState(() { _busy = false; _error = e.message; });
      }
    }
  }

  @override
  Widget build(BuildContext context) => AlertDialog(title: Text('${widget.net.name} net hedefi'), scrollable: true,
      content: TextField(controller: _value, autofocus: true, enabled: !_busy, keyboardType: const TextInputType.numberWithOptions(decimal: true),
          inputFormatters: [FilteringTextInputFormatter.allow(RegExp('[0-9.,]'))], decoration: InputDecoration(labelText: 'Hedef net', errorText: _error)),
      actions: [
        TextButton(onPressed: _busy ? null : () => Navigator.pop(context, false), child: const Text('Vazgeç')),
        TextButton(onPressed: _busy ? null : _save, child: const Text('Kaydet')),
      ]);
}
