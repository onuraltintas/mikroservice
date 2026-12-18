import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/dates.dart';
import '../../core/json.dart';
import '../../ui/widgets.dart';
import 'guardian_api.dart';

/// One child: lessons, attendance, homework and, for the payer, the payments. Read-only.
class ChildScreen extends ConsumerStatefulWidget {
  const ChildScreen({super.key, required this.id});
  final String id;
  @override
  ConsumerState<ChildScreen> createState() => _ChildScreenState();
}

class _ChildScreenState extends ConsumerState<ChildScreen> {
  late Future<Child?> _child = _find();

  Future<Child?> _find() async => (await ref.read(guardianApiProvider).children()).where((c) => c.id == widget.id).firstOrNull;

  @override
  Widget build(BuildContext context) => FutureBuilder<Child?>(future: _child, builder: (context, snap) {
        if (snap.connectionState != ConnectionState.done) {
          return const SubPage(title: 'Öğrenci', child: Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor')));
        }
        if (snap.hasError) {
          final e = snap.error;
          return SubPage(title: 'Öğrenci', child: StateMessage(icon: Icons.error_outline_rounded, title: 'Yüklenemedi',
              text: e is ApiError ? e.message : 'Bir sorun oluştu. Tekrar deneyin.', action: 'Tekrar deneyin',
              onAction: () => setState(() => _child = _find())));
        }
        final child = snap.data;
        if (child == null) {
          return SubPage(title: 'Öğrenci', child: StateMessage(icon: Icons.link_off_rounded, title: 'Bu öğrenci artık bağlı değil',
              text: 'Kurum veli bağlantısını kaldırmış olabilir. Sorunuz varsa kurumla görüşün.', action: 'Öğrencilere dön',
              onAction: () => context.go('/cocuklar')));
        }
        final tabs = [
          ('Program', _LessonsTab(child.id)),
          ('Yoklama', _AttendanceTab(child.id)),
          ('Ödevler', _HomeworkTab(child.id)),
          if (child.isPayer) ('Ödemeler', _FinanceTab(child.id)),
        ];
        return DefaultTabController(length: tabs.length, child: Scaffold(
            appBar: AppBar(title: Text(child.name), bottom: TabBar(isScrollable: true, tabAlignment: TabAlignment.start,
                tabs: [for (final (label, _) in tabs) Tab(text: label)])),
            body: SafeArea(child: Center(child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 720),
                child: TabBarView(children: [for (final (_, view) in tabs) view]))))));
      });
}

Widget _list(List<Widget> children) => ListView(physics: const AlwaysScrollableScrollPhysics(), padding: const EdgeInsets.all(16), children: [
      for (final c in children) Padding(padding: const EdgeInsets.only(bottom: 10), child: c),
    ]);

Text _muted(BuildContext context, String text) => Text(text, style: TextStyle(fontSize: 14, color: context.colors.text2));

class _Chip extends StatelessWidget {
  const _Chip(this.text, {this.strong = false});
  final String text;
  final bool strong;
  @override
  Widget build(BuildContext context) => Container(padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 3),
      decoration: BoxDecoration(color: strong ? context.colors.dangerSoft : context.colors.brandSoft, borderRadius: BorderRadius.circular(20)),
      child: Text(text, style: TextStyle(fontSize: 13, fontWeight: FontWeight.w700, color: strong ? context.colors.danger : context.colors.brandText)));
}

class _LessonsTab extends ConsumerWidget {
  const _LessonsTab(this.child);
  final String child;
  @override
  Widget build(BuildContext context, WidgetRef ref) => Loader<List<Lesson>>(
      load: () => ref.read(guardianApiProvider).lessons(child),
      isEmpty: (l) => l.isEmpty,
      empty: const StateMessage(icon: Icons.event_outlined, title: 'Yaklaşan ders yok', text: 'Kurum ders eklediğinde burada görünür.'),
      builder: (context, lessons) => _list([
        for (final l in lessons) Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(children: [
            Expanded(child: Text(l.courseName, style: TextStyle(fontWeight: FontWeight.w700,
                decoration: l.cancelled ? TextDecoration.lineThrough : null))),
            if (l.cancelled) const _Chip('İptal', strong: true),
          ]),
          const SizedBox(height: 2),
          Text(lessonTime(l.startsAt, l.endsAt)),
          if ([l.subject, l.groupName, l.teacherName].nonNulls.join(' · ') case final info when info.isNotEmpty) _muted(context, info),
        ])),
      ]));
}

class _AttendanceTab extends ConsumerWidget {
  const _AttendanceTab(this.child);
  final String child;
  @override
  Widget build(BuildContext context, WidgetRef ref) => Loader<List<Attendance>>(
      load: () => ref.read(guardianApiProvider).attendance(child),
      isEmpty: (a) => a.isEmpty,
      empty: const StateMessage(icon: Icons.fact_check_outlined, title: 'Yoklama kaydı yok', text: 'Öğretmen yoklama aldığında burada görünür.'),
      builder: (context, records) => _list([
        Panel(child: Text(attendanceSummary(records.map((r) => r.status)), style: const TextStyle(fontWeight: FontWeight.w700))),
        for (final r in records) Panel(child: Row(children: [
          Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Text(r.courseName, style: const TextStyle(fontWeight: FontWeight.w700)),
            Text(lessonTime(r.startsAt, r.endsAt)),
            if (r.subject != null) _muted(context, r.subject!),
          ])),
          const SizedBox(width: 8),
          _Chip(attendanceText(r.status), strong: r.status == 'Absent'),
        ])),
      ]));
}

class _HomeworkTab extends ConsumerWidget {
  const _HomeworkTab(this.child);
  final String child;
  @override
  Widget build(BuildContext context, WidgetRef ref) => Loader<List<Homework>>(
      load: () => ref.read(guardianApiProvider).homework(child),
      isEmpty: (h) => h.isEmpty,
      empty: const StateMessage(icon: Icons.assignment_outlined, title: 'Ödev yok', text: 'Öğretmen ödev verdiğinde burada görünür.'),
      builder: (context, items) => _list([
        for (final h in items) Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
            Expanded(child: Text(h.title, style: const TextStyle(fontWeight: FontWeight.w700))),
            if (h.completion != 'NotMarked') ...[const SizedBox(width: 8), _Chip(completionText(h.completion), strong: h.completion == 'NotDone')],
          ]),
          _muted(context, [h.courseName, if (h.dueAt != null) 'Teslim ${istanbulDateTime(h.dueAt!)}'].join(' · ')),
          if (h.instructions != null) ...[const SizedBox(height: 6), Text(h.instructions!)],
          if (h.score != null) ...[const SizedBox(height: 6), Text('Puan: ${decimal(h.score!)}', style: const TextStyle(fontWeight: FontWeight.w700))],
          if (h.feedback != null) ...[const SizedBox(height: 4), Text('Öğretmenin değerlendirmesi: ${h.feedback}')],
          if (h.note != null) ...[const SizedBox(height: 4), _muted(context, 'Öğretmen notu: ${h.note}')],
        ])),
      ]));
}

class _FinanceTab extends ConsumerWidget {
  const _FinanceTab(this.child);
  final String child;
  @override
  Widget build(BuildContext context, WidgetRef ref) => Loader<Finance>(
      load: () => ref.read(guardianApiProvider).finance(child),
      builder: (context, f) {
        final open = f.installments.where((i) => i.remaining > 0).toList();
        return _list([
          Panel(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
            _muted(context, 'Kalan borç'),
            Text(money(f.balance), style: Theme.of(context).textTheme.headlineSmall),
            const SizedBox(height: 4),
            _muted(context, 'Toplam ${money(f.totalCharges)} · Ödenen ${money(f.totalPayments)}'),
          ])),
          Semantics(header: true, child: Text('Bekleyen taksitler', style: Theme.of(context).textTheme.titleMedium)),
          if (open.isEmpty) _muted(context, 'Bekleyen taksit yok.'),
          for (final i in open) Panel(child: Row(children: [
            Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(i.label.isEmpty ? 'Taksit' : i.label, style: const TextStyle(fontWeight: FontWeight.w700)),
              _muted(context, 'Son gün ${dueText(i.dueOn)}${i.remaining < i.amount ? ' · Tutar ${money(i.amount)}' : ''}'),
            ])),
            Text(money(i.remaining), style: const TextStyle(fontWeight: FontWeight.w700)),
          ])),
          Semantics(header: true, child: Text('Ödemeler', style: Theme.of(context).textTheme.titleMedium)),
          if (f.payments.isEmpty) _muted(context, 'Henüz ödeme kaydı yok.'),
          for (final p in f.payments) Panel(child: Row(children: [
            Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
              Text(money(p.amount), style: const TextStyle(fontWeight: FontWeight.w700)),
              _muted(context, [if (p.receivedAt != null) istanbulDateTime(p.receivedAt!), paymentMethodText(p.method)].join(' · ')),
            ])),
          ])),
          _muted(context, 'Ödemeler kurumda yapılır; bu sayfa yalnızca bilgi içindir.'),
        ]);
      });
}
