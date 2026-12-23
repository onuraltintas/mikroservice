import 'package:flutter/material.dart';
import 'package:flutter_animate/flutter_animate.dart';
import 'package:go_router/go_router.dart';

import '../app/theme.dart';
import '../core/api.dart';

/// A module accent (icon tile colour and its soft background).
class Accent {
  const Accent(this.fg, this.bg);
  final Color fg;
  final Color bg;
  static Accent finance(BuildContext c) => Accent(c.c.mFinance, c.c.mFinanceSoft);
  static Accent payment(BuildContext c) => Accent(c.c.mPayment, c.c.mPaymentSoft);
  static Accent notice(BuildContext c) => Accent(c.c.mNotice, c.c.mNoticeSoft);
  static Accent announce(BuildContext c) => Accent(c.c.mAnnounce, c.c.mAnnounceSoft);
  static Accent ticket(BuildContext c) => Accent(c.c.mTicket, c.c.mTicketSoft);
  static Accent report(BuildContext c) => Accent(c.c.mReport, c.c.mReportSoft);
  static Accent structure(BuildContext c) => Accent(c.c.mStructure, c.c.mStructureSoft);
  static Accent member(BuildContext c) => Accent(c.c.mMember, c.c.mMemberSoft);
}

class IconTile extends StatelessWidget {
  const IconTile(this.icon, this.accent, {super.key, this.size = 44});
  final IconData icon;
  final Accent accent;
  final double size;
  @override
  Widget build(BuildContext context) => Container(
        width: size, height: size,
        decoration: BoxDecoration(color: accent.bg, borderRadius: BorderRadius.circular(size * .3)),
        child: Icon(icon, color: accent.fg, size: size * .5));
}

class StatCard extends StatelessWidget {
  const StatCard({super.key, required this.label, required this.value, required this.icon, required this.accent, this.hint, this.valueColor, this.onTap});
  final String label, value;
  final String? hint;
  final IconData icon;
  final Accent accent;
  final Color? valueColor;
  final VoidCallback? onTap;
  @override
  Widget build(BuildContext context) => Card(
        child: InkWell(
          borderRadius: BorderRadius.circular(16), onTap: onTap,
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Row(children: [
              IconTile(icon, accent),
              const SizedBox(width: 12),
              Expanded(child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
                Text(label, style: TextStyle(color: context.c.text3, fontWeight: FontWeight.w600, fontSize: 13)),
                FittedBox(fit: BoxFit.scaleDown, alignment: Alignment.centerLeft,
                    child: Text(value, style: Theme.of(context).textTheme.titleLarge?.copyWith(color: valueColor, fontFeatures: const [FontFeature.tabularFigures()]))),
                if (hint != null) Text(hint!, style: TextStyle(color: context.c.text3, fontSize: 12)),
              ])),
            ]),
          ),
        ),
      );
}

class Section extends StatelessWidget {
  const Section({super.key, required this.title, required this.child, this.action});
  final String title;
  final Widget child;
  final Widget? action;
  @override
  Widget build(BuildContext context) => Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Padding(padding: const EdgeInsets.fromLTRB(4, 18, 4, 8),
            child: Row(children: [Expanded(child: Text(title, style: Theme.of(context).textTheme.titleMedium)), if (action != null) action!])),
        child,
      ]);
}

class EmptyView extends StatelessWidget {
  const EmptyView({super.key, required this.icon, required this.title, this.text, this.accent});
  final IconData icon;
  final String title;
  final String? text;
  final Accent? accent;
  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.symmetric(vertical: 36, horizontal: 20),
        child: Column(children: [
          IconTile(icon, accent ?? Accent.finance(context), size: 60).animate().scale(duration: 320.ms, curve: Curves.easeOutBack),
          const SizedBox(height: 12),
          Text(title, style: Theme.of(context).textTheme.titleMedium, textAlign: TextAlign.center),
          if (text != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text(text!, textAlign: TextAlign.center, style: TextStyle(color: context.c.text3))),
        ]),
      );
}

class Pill extends StatelessWidget {
  const Pill(this.text, {super.key, this.fg, this.bg});
  final String text;
  final Color? fg, bg;
  @override
  Widget build(BuildContext context) => Container(
        padding: const EdgeInsets.symmetric(horizontal: 9, vertical: 3),
        decoration: BoxDecoration(color: bg ?? context.c.surface2, borderRadius: BorderRadius.circular(99)),
        child: Text(text, style: TextStyle(color: fg ?? context.c.text2, fontSize: 11.5, fontWeight: FontWeight.w700)));
}

/// Loads [load] and shows a spinner, an error with retry, or [builder]; pull to refresh.
class Loader<T> extends StatefulWidget {
  const Loader({super.key, required this.load, required this.builder, this.refreshOnReturn = false});
  final Future<T> Function() load;
  /// 23.12.2026: for the home page. Loads again when a page opened over it closes and when the app comes back to the
  /// front (at most once a minute); the old figures stay on screen meanwhile, and also when that load fails.
  final bool refreshOnReturn;
  final Widget Function(BuildContext, T, Future<void> Function() reload) builder;
  @override
  State<Loader<T>> createState() => _LoaderState<T>();
}

/// The clock behind the once-a-minute limit; replaced in tests.
@visibleForTesting
DateTime Function() loaderNow = DateTime.now;

class _LoaderState<T> extends State<Loader<T>> with WidgetsBindingObserver {
  late Future<T> _f = _start();
  late DateTime _startedAt;
  int _run = 0;
  GoRouterDelegate? _routes;
  String? _location;
  bool _covered = false;

  Future<T> _start() {
    _run++;
    _startedAt = loaderNow();
    return widget.load();
  }

  Future<void> reload() async {
    final f = _start();
    setState(() { _f = f; });
    await f;
  }

  Future<void> _refreshQuietly() async {
    final f = _start();
    final run = _run;
    try {
      await f;
      if (mounted && run == _run) setState(() { _f = f; });
    } catch (_) {/* the old figures stay; pulling down shows the error */}
  }

  @override
  void initState() {
    super.initState();
    if (widget.refreshOnReturn) WidgetsBinding.instance.addObserver(this);
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (!widget.refreshOnReturn || _routes != null) return;
    _location = GoRouterState.of(context).matchedLocation;
    _routes = GoRouter.of(context).routerDelegate..addListener(_onRoute);
  }

  void _onRoute() {
    final onTop = _routes!.currentConfiguration.lastOrNull?.matchedLocation == _location;
    if (onTop && _covered) _refreshQuietly();
    _covered = !onTop;
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed && !_covered && loaderNow().difference(_startedAt) >= const Duration(minutes: 1)) _refreshQuietly();
  }

  @override
  void dispose() {
    _routes?.removeListener(_onRoute);
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => FutureBuilder<T>(
        future: _f,
        builder: (context, s) {
          final keepOld = widget.refreshOnReturn && s.hasData;
          if (s.connectionState != ConnectionState.done && !keepOld) return const Center(child: Padding(padding: EdgeInsets.all(40), child: CircularProgressIndicator()));
          if (s.hasError) {
            return ListView(children: [
              EmptyView(icon: Icons.cloud_off_rounded, title: 'Yüklenemedi', text: s.error is ApiError ? s.error.toString() : 'Bağlantınızı kontrol edin.', accent: Accent.ticket(context)),
              Center(child: OutlinedButton.icon(onPressed: reload, icon: const Icon(Icons.refresh), label: const Text('Tekrar dene'))),
            ]);
          }
          return RefreshIndicator(onRefresh: reload, child: widget.builder(context, s.data as T, reload));
        },
      );
}

/// 18.12.2026: like [Loader] for a list read page by page. [builder] gets the rows so far and a "Daha fazla göster"
/// button to put under them (null when the last page came back short), so a list no longer stops at a fixed row count.
class PagedLoader extends StatefulWidget {
  const PagedLoader({super.key, required this.load, required this.builder, this.pageSize = 50});
  final Future<List<dynamic>> Function(int skip, int take) load;
  final Widget Function(BuildContext, List<dynamic> rows, Widget? more, Future<void> Function() reload) builder;
  final int pageSize;
  @override
  State<PagedLoader> createState() => _PagedLoaderState();
}

class _PagedLoaderState extends State<PagedLoader> {
  List<dynamic>? _rows;
  Object? _error;
  bool _more = false, _busy = false;
  int _run = 0;

  @override
  void initState() { super.initState(); reload(); }

  Future<void> reload() => _read(0);

  Future<void> _read(int skip) async {
    final run = ++_run;
    setState(() { _busy = true; if (skip == 0) _error = null; });
    try {
      final page = await widget.load(skip, widget.pageSize);
      if (!mounted || run != _run) return;
      setState(() { _rows = skip == 0 ? page : [...?_rows, ...page]; _more = page.length == widget.pageSize; _busy = false; });
    } catch (e) {
      if (!mounted || run != _run) return;
      setState(() { _busy = false; if (skip == 0) _error = e; });
      if (skip > 0) toast(context, e is ApiError ? e.toString() : 'Yüklenemedi.', error: true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final rows = _rows;
    if (rows == null || _error != null) {
      if (_error == null) return const Center(child: Padding(padding: EdgeInsets.all(40), child: CircularProgressIndicator()));
      return ListView(children: [
        EmptyView(icon: Icons.cloud_off_rounded, title: 'Yüklenemedi', text: _error is ApiError ? _error.toString() : 'Bağlantınızı kontrol edin.', accent: Accent.ticket(context)),
        Center(child: OutlinedButton.icon(onPressed: reload, icon: const Icon(Icons.refresh), label: const Text('Tekrar dene'))),
      ]);
    }
    final more = _more ? MoreButton(busy: _busy, onPressed: () => _read(rows.length)) : null;
    return RefreshIndicator(onRefresh: reload, child: widget.builder(context, rows, more, reload));
  }
}

/// The "Daha fazla göster" button under a list read page by page.
class MoreButton extends StatelessWidget {
  const MoreButton({super.key, required this.onPressed, this.busy = false, this.label = 'Daha fazla göster'});
  final VoidCallback onPressed;
  final bool busy;
  final String label;
  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.symmetric(vertical: 8),
        child: SizedBox(width: double.infinity, child: OutlinedButton.icon(
          onPressed: busy ? null : onPressed,
          icon: busy ? const SizedBox(width: 16, height: 16, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.expand_more_rounded),
          label: Text(label))),
      );
}

void toast(BuildContext context, String text, {bool error = false}) {
  ScaffoldMessenger.of(context)
    ..hideCurrentSnackBar()
    ..showSnackBar(SnackBar(content: Text(text), backgroundColor: error ? context.c.danger : null));
}

Future<String?> askReason(BuildContext context, String title, {String confirm = 'Onayla', bool danger = false}) {
  final ctl = TextEditingController();
  return showDialog<String>(
    context: context,
    builder: (c) => AlertDialog(
      title: Text(title),
      content: TextField(controller: ctl, maxLines: 3, decoration: const InputDecoration(labelText: 'Gerekçe')),
      actions: [
        TextButton(onPressed: () => Navigator.pop(c), child: const Text('Vazgeç')),
        FilledButton(style: danger ? FilledButton.styleFrom(backgroundColor: c.c.danger) : null,
            onPressed: () { if (ctl.text.trim().isNotEmpty) Navigator.pop(c, ctl.text.trim()); }, child: Text(confirm)),
      ],
    ),
  );
}
