import 'package:flutter/material.dart';

import '../app/theme.dart';
import '../core/api.dart';
import '../core/dates.dart';

class BrandMark extends StatelessWidget {
  const BrandMark({super.key, this.size = 56});
  final double size;
  @override
  Widget build(BuildContext context) => ClipRRect(borderRadius: BorderRadius.circular(size * .24),
      child: Image.asset('assets/brand/maxkampus.png', width: size, height: size, semanticLabel: 'maxkampüs'));
}

/// A white card; on the dark theme it has no shadow.
class Panel extends StatelessWidget {
  const Panel({super.key, required this.child, this.padding = const EdgeInsets.all(16)});
  final Widget child;
  final EdgeInsetsGeometry padding;
  @override
  Widget build(BuildContext context) => DecoratedBox(
      decoration: BoxDecoration(borderRadius: BorderRadius.circular(radiusCard), boxShadow: context.colors.shadow),
      child: Material(color: context.colors.surface, borderRadius: BorderRadius.circular(radiusCard), clipBehavior: Clip.antiAlias,
          child: Padding(padding: padding, child: child)));
}

/// A small number that says how much is waiting.
class CountBadge extends StatelessWidget {
  const CountBadge(this.count, {super.key, required this.label});
  final int count;
  final String label;
  @override
  Widget build(BuildContext context) => Semantics(label: label, child: ExcludeSemantics(child: Container(
      constraints: const BoxConstraints(minWidth: 22), padding: const EdgeInsets.symmetric(horizontal: 6, vertical: 2),
      decoration: BoxDecoration(color: context.colors.brand, borderRadius: BorderRadius.circular(11)),
      child: Text(count > 99 ? '99+' : '$count', textAlign: TextAlign.center, textScaler: MediaQuery.textScalerOf(context).clamp(maxScaleFactor: 1.3),
          style: TextStyle(fontSize: 12, height: 1.3, fontWeight: FontWeight.w700, color: context.colors.onBrand)))));
}

/// An error under a form; read out by the screen reader as soon as it appears.
class ErrorNote extends StatelessWidget {
  const ErrorNote(this.message, {super.key});
  final String message;
  @override
  Widget build(BuildContext context) => Semantics(liveRegion: true, container: true, child: Container(
      padding: const EdgeInsets.all(12), decoration: BoxDecoration(color: context.colors.dangerSoft, borderRadius: BorderRadius.circular(radiusControl)),
      child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Icon(Icons.error_outline_rounded, size: 20, color: context.colors.danger),
        const SizedBox(width: 10),
        Expanded(child: Text(message, style: TextStyle(color: context.colors.danger, fontWeight: FontWeight.w600))),
      ])));
}

/// Shown when displaying cached data because the server could not be reached.
class OfflineNote extends StatelessWidget {
  const OfflineNote(this.savedAt, {super.key});
  final DateTime savedAt;
  @override
  Widget build(BuildContext context) {
    final t = istanbul(savedAt);
    final stamp = '${dayMonth(t)} ${clock(t.hour * 60 + t.minute)}${clockLocative(t.hour, t.minute)}';
    return Semantics(liveRegion: true, container: true, child: Container(
        padding: const EdgeInsets.all(12),
        decoration: BoxDecoration(color: context.colors.muted, borderRadius: BorderRadius.circular(radiusControl),
            border: Border.all(color: context.colors.border)),
        child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Icon(Icons.cloud_off_rounded, size: 20, color: context.colors.text2),
          const SizedBox(width: 10),
          Expanded(child: Text('İnternet yok. $stamp kaydedilen bilgiler gösteriliyor.',
              style: TextStyle(color: context.colors.text, fontWeight: FontWeight.w600))),
        ])));
  }
}

/// A whole screen or section that has nothing to list: what happened and what to do next.
class StateMessage extends StatelessWidget {
  const StateMessage({super.key, required this.icon, required this.title, required this.text, this.action, this.onAction});
  final IconData icon;
  final String title, text;
  final String? action;
  final VoidCallback? onAction;
  @override
  Widget build(BuildContext context) => Center(child: SingleChildScrollView(padding: const EdgeInsets.all(24), child: ConstrainedBox(
      constraints: const BoxConstraints(maxWidth: 420),
      child: Column(mainAxisSize: MainAxisSize.min, children: [
        CircleAvatar(radius: 32, backgroundColor: context.colors.brandSoft, child: Icon(icon, size: 30, color: context.colors.brandText)),
        const SizedBox(height: 16),
        Semantics(header: true, child: Text(title, textAlign: TextAlign.center, style: Theme.of(context).textTheme.titleLarge)),
        const SizedBox(height: 8),
        Text(text, textAlign: TextAlign.center, style: TextStyle(color: context.colors.text2)),
        if (action != null) ...[const SizedBox(height: 20), FilledButton(onPressed: onAction, child: Text(action!))],
      ]))));
}

/// A page opened above the tabs, with a back button.
class SubPage extends StatelessWidget {
  const SubPage({super.key, required this.title, required this.child});
  final String title;
  final Widget child;
  @override
  Widget build(BuildContext context) => Scaffold(appBar: AppBar(title: Text(title)),
      body: SafeArea(child: Center(child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 720), child: child))));
}

/// Moves between months; [last] is the latest one offered.
class MonthBar extends StatelessWidget {
  const MonthBar({super.key, required this.month, required this.onChanged, this.last});
  final DateTime month;
  final DateTime? last;
  final ValueChanged<DateTime> onChanged;
  @override
  Widget build(BuildContext context) => Padding(padding: const EdgeInsets.fromLTRB(8, 4, 8, 0), child: Row(children: [
        IconButton(onPressed: () => onChanged(DateTime.utc(month.year, month.month - 1)), icon: const Icon(Icons.chevron_left_rounded), tooltip: 'Önceki ay'),
        Expanded(child: Semantics(liveRegion: true, child: Text(monthYear(month), textAlign: TextAlign.center, style: Theme.of(context).textTheme.titleMedium))),
        IconButton(onPressed: last == null || month.isBefore(last!) ? () => onChanged(DateTime.utc(month.year, month.month + 1)) : null, icon: const Icon(Icons.chevron_right_rounded), tooltip: 'Sonraki ay'),
      ]));
}

/// Loads data for a screen and shows waiting, error (with a retry) and empty states. Pull down to refresh.
/// [builder] returns a scrollable.
class Loader<T> extends StatefulWidget {
  const Loader({super.key, required this.load, required this.builder, this.isEmpty, this.empty});
  final Future<T> Function() load;
  final Widget Function(BuildContext context, T data) builder;
  final bool Function(T data)? isEmpty;
  final Widget? empty;
  @override
  LoaderState<T> createState() => LoaderState<T>();
}

class LoaderState<T> extends State<Loader<T>> {
  T? _data;
  ApiError? _error;
  bool _loaded = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  /// Triggers a fresh load while preserving current content if already loaded.
  Future<void> reload() => _load();

  Future<void> _load() async {
    try {
      final data = await widget.load();
      if (mounted) setState(() { _data = data; _loaded = true; _error = null; });
    } catch (e) {
      if (!mounted) return;
      final error = e is ApiError ? e : const ApiError('Bir sorun oluştu. Tekrar deneyin.');
      // The right to see it is gone: it leaves the screen too.
      if (error.status == 403) {
        setState(() { _loaded = false; _data = null; _error = error; });
        return;
      }
      // A failed refresh keeps what is already on the screen.
      if (_loaded) { toast(context, error.message); } else { setState(() => _error = error); }
    }
  }

  @override
  Widget build(BuildContext context) {
    if (_error case final error? when !_loaded) {
      return StateMessage(icon: error.status == null ? Icons.wifi_off_rounded : Icons.error_outline_rounded, title: 'Yüklenemedi', text: error.message,
          action: 'Tekrar deneyin', onAction: () { setState(() => _error = null); _load(); });
    }
    if (!_loaded) return const Center(child: CircularProgressIndicator(semanticsLabel: 'Yükleniyor'));
    final data = _data as T;
    if (widget.empty != null && (widget.isEmpty?.call(data) ?? false)) {
      return RefreshIndicator(onRefresh: _load, child: LayoutBuilder(builder: (_, box) => SingleChildScrollView(
          physics: const AlwaysScrollableScrollPhysics(), child: SizedBox(height: box.maxHeight, child: widget.empty))));
    }
    return RefreshIndicator(onRefresh: _load, child: widget.builder(context, data));
  }
}

/// A main button that shows it is working and cannot be pressed twice.
class BusyButton extends StatelessWidget {
  const BusyButton({super.key, required this.label, required this.busy, required this.onPressed});
  final String label;
  final bool busy;
  final VoidCallback? onPressed;
  @override
  Widget build(BuildContext context) => FilledButton(onPressed: busy ? null : onPressed, child: busy
      ? const SizedBox.square(dimension: 20, child: CircularProgressIndicator(strokeWidth: 2, semanticsLabel: 'Bekle'))
      : Text(label));
}

/// Asks before something that cannot be taken back. False when the user steps back.
Future<bool> ask(BuildContext context, String title, String text, String action) async => await showDialog<bool>(context: context, builder: (c) => AlertDialog(
      title: Text(title), content: Text(text), actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
        TextButton(onPressed: () => Navigator.pop(c, true), child: Text(action)),
      ])) ?? false;

/// Keeps a page open while it is saving, and asks before leaving what was not saved.
class UnsavedGuard extends StatelessWidget {
  const UnsavedGuard({super.key, required this.unsaved, required this.busy, required this.title, required this.text, required this.onDiscard, required this.child});
  final bool unsaved, busy;
  final String title, text;

  /// Drops what was not saved, so the page may close.
  final VoidCallback onDiscard;
  final Widget child;
  @override
  Widget build(BuildContext context) => PopScope(canPop: !unsaved && !busy, onPopInvokedWithResult: (popped, _) async {
        if (popped || busy || !await ask(context, title, text, 'Kaydetmeden çık') || !context.mounted) return;
        onDiscard();
        WidgetsBinding.instance.addPostFrameCallback((_) { if (context.mounted) Navigator.of(context).pop(); });
      }, child: child);
}

void toast(BuildContext context, String message) =>
    ScaffoldMessenger.of(context)..hideCurrentSnackBar()..showSnackBar(SnackBar(content: Text(message)));
