import 'dart:convert';
import 'dart:io';

import 'package:file_selector/file_selector.dart' as fs;
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';
import 'package:intl/intl.dart';
import 'package:path_provider/path_provider.dart';
import 'package:share_plus/share_plus.dart';

import '../app/theme.dart';
import '../core/api.dart';
import 'widgets.dart';

/// 15.12.2026 (mobil Faz 0): the shared building blocks of every list, filter and report screen.

// ---------------------------------------------------------------- periods

/// A date range the user picked for a list or a report.
@immutable
class PeriodRange {
  const PeriodRange(this.from, this.to, this.label);
  final DateTime from;
  final DateTime to;
  final String label;

  static final _iso = DateFormat('yyyy-MM-dd');
  String get fromIso => _iso.format(from);
  String get toIso => _iso.format(to);

  static DateTime _today() { final n = DateTime.now(); return DateTime(n.year, n.month, n.day); }
  static const _months = ['Ocak', 'Şubat', 'Mart', 'Nisan', 'Mayıs', 'Haziran', 'Temmuz', 'Ağustos', 'Eylül', 'Ekim', 'Kasım', 'Aralık'];

  static PeriodRange month(int year, int month) =>
      PeriodRange(DateTime(year, month), DateTime(year, month + 1, 0), '${_months[month - 1]} $year');
  static PeriodRange thisMonth() { final t = _today(); return month(t.year, t.month); }
  static PeriodRange lastMonth() { final t = _today(); return month(t.month == 1 ? t.year - 1 : t.year, t.month == 1 ? 12 : t.month - 1); }
  static PeriodRange quarter(int year, int q) => PeriodRange(DateTime(year, (q - 1) * 3 + 1), DateTime(year, q * 3 + 1, 0), '$year $q. çeyrek');
  static PeriodRange thisQuarter() { final t = _today(); return quarter(t.year, (t.month - 1) ~/ 3 + 1); }
  static PeriodRange year(int y) => PeriodRange(DateTime(y), DateTime(y, 12, 31), '$y');
  static PeriodRange thisYear() => year(_today().year);
  static PeriodRange last12Months() { final t = _today(); return PeriodRange(DateTime(t.year - 1, t.month, t.day + 1), t, 'Son 12 ay'); }

  /// "2026-10" for a one-month range, otherwise null (some lists filter by period).
  String? get periodKey => from.day == 1 && to == DateTime(from.year, from.month + 1, 0) ? '${from.year.toString().padLeft(4, '0')}-${from.month.toString().padLeft(2, '0')}' : null;

  @override
  bool operator ==(Object other) => other is PeriodRange && other.from == from && other.to == to;
  @override
  int get hashCode => Object.hash(from, to);
}

/// A bottom sheet with the usual ranges and a custom one.
Future<PeriodRange?> pickPeriod(BuildContext context, PeriodRange current) async {
  final options = [PeriodRange.thisMonth(), PeriodRange.lastMonth(), PeriodRange.thisQuarter(), PeriodRange.thisYear(),
    PeriodRange.year(DateTime.now().year - 1), PeriodRange.last12Months()];
  return showModalBottomSheet<PeriodRange>(
    context: context, showDragHandle: true,
    builder: (c) => SafeArea(child: ListView(shrinkWrap: true, children: [
      const Padding(padding: EdgeInsets.fromLTRB(20, 0, 20, 8), child: Text('Dönem', style: TextStyle(fontSize: 17, fontWeight: FontWeight.w800))),
      for (final o in options) ListTile(
        title: Text(o.label), trailing: o == current ? Icon(Icons.check_rounded, color: c.c.brand) : null,
        onTap: () => Navigator.pop(c, o)),
      ListTile(leading: const Icon(Icons.date_range_rounded), title: const Text('Tarih aralığı seç'), onTap: () async {
        final r = await showDateRangePicker(context: c, firstDate: DateTime(2020), lastDate: DateTime(DateTime.now().year + 1, 12, 31),
            initialDateRange: DateTimeRange(start: current.from, end: current.to), locale: const Locale('tr', 'TR'));
        if (r != null && c.mounted) {
          final f = DateFormat('dd.MM.yyyy');
          Navigator.pop(c, PeriodRange(r.start, r.end, '${f.format(r.start)} – ${f.format(r.end)}'));
        }
      }),
    ])),
  );
}

// ---------------------------------------------------------------- filters

/// One filter of a list: a label and the chosen value's text (null = not set).
class FilterSpec {
  const FilterSpec({required this.label, required this.icon, required this.value, required this.onTap, this.onClear});
  final String label;
  final IconData icon;
  final String? value;
  final VoidCallback onTap;
  final VoidCallback? onClear;
}

/// A wrapping row of filter chips; a set filter shows its value and a clear button (UX: chips wrap, never clip).
class FilterBar extends StatelessWidget {
  const FilterBar({super.key, required this.filters, this.search, this.onSearch});
  final List<FilterSpec> filters;
  final String? search;
  final ValueChanged<String>? onSearch;
  @override
  Widget build(BuildContext context) => Padding(
        padding: const EdgeInsets.fromLTRB(16, 8, 16, 4),
        child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          if (onSearch != null) Padding(padding: const EdgeInsets.only(bottom: 8), child: SearchField(initial: search ?? '', onChanged: onSearch!)),
          Wrap(spacing: 8, runSpacing: 8, children: [
            for (final f in filters) InputChip(
              avatar: Icon(f.icon, size: 18, color: f.value == null ? context.c.text2 : context.c.brandStrong),
              label: Text(f.value == null ? f.label : '${f.label}: ${f.value}'),
              selected: f.value != null,
              showCheckmark: false,
              selectedColor: context.c.brandSoft,
              labelStyle: TextStyle(fontWeight: FontWeight.w700, color: f.value == null ? context.c.text2 : context.c.brandStrong),
              onPressed: f.onTap,
              onDeleted: f.value != null ? f.onClear : null,
              deleteButtonTooltipMessage: '${f.label} filtresini kaldır',
              materialTapTargetSize: MaterialTapTargetSize.padded),
          ]),
        ]),
      );
}

/// A search box that waits for the user to stop typing (300 ms) before it searches.
class SearchField extends StatefulWidget {
  const SearchField({super.key, required this.initial, required this.onChanged, this.hint = 'Ara'});
  final String initial;
  final ValueChanged<String> onChanged;
  final String hint;
  @override
  State<SearchField> createState() => _SearchFieldState();
}

class _SearchFieldState extends State<SearchField> {
  late final _ctl = TextEditingController(text: widget.initial);
  DateTime _last = DateTime.now();
  @override
  void dispose() { _ctl.dispose(); super.dispose(); }
  @override
  Widget build(BuildContext context) => TextField(
        controller: _ctl,
        textInputAction: TextInputAction.search,
        decoration: InputDecoration(prefixIcon: const Icon(Icons.search_rounded), hintText: widget.hint,
            suffixIcon: _ctl.text.isEmpty ? null : IconButton(tooltip: 'Temizle', icon: const Icon(Icons.close_rounded),
                onPressed: () { _ctl.clear(); setState(() {}); widget.onChanged(''); })),
        onChanged: (v) {
          setState(() {});
          final at = _last = DateTime.now();
          Future.delayed(const Duration(milliseconds: 300), () { if (at == _last && mounted) widget.onChanged(v.trim()); });
        },
      );
}

/// A single-choice sheet for a filter (block, status, type…). Returns the chosen key, or '' to clear.
Future<String?> pickOne(BuildContext context, String title, Map<String, String> options, String? current) => showModalBottomSheet<String>(
      context: context, showDragHandle: true, isScrollControlled: true,
      builder: (c) => SafeArea(child: ConstrainedBox(
        constraints: BoxConstraints(maxHeight: MediaQuery.of(c).size.height * .7),
        child: ListView(shrinkWrap: true, children: [
          Padding(padding: const EdgeInsets.fromLTRB(20, 0, 20, 8), child: Text(title, style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w800))),
          if (current != null) ListTile(leading: const Icon(Icons.filter_alt_off_rounded), title: const Text('Hepsi'), onTap: () => Navigator.pop(c, '')),
          for (final e in options.entries) ListTile(
            title: Text(e.value), trailing: e.key == current ? Icon(Icons.check_rounded, color: c.c.brand) : null,
            onTap: () => Navigator.pop(c, e.key)),
        ]),
      )),
    );

// ---------------------------------------------------------------- loading states

/// Grey placeholder rows while a list loads (keeps the layout from jumping).
class SkeletonList extends StatelessWidget {
  const SkeletonList({super.key, this.rows = 6});
  final int rows;
  @override
  Widget build(BuildContext context) => ListView.separated(
        padding: const EdgeInsets.all(16), physics: const NeverScrollableScrollPhysics(), itemCount: rows,
        separatorBuilder: (_, __) => const SizedBox(height: 10),
        itemBuilder: (_, i) => Container(height: 64, decoration: BoxDecoration(color: context.c.surface2, borderRadius: BorderRadius.circular(16))),
      );
}

/// Like [Loader], but keeps the last answer on the phone: without internet it shows that, with the time it was fetched.
class CachedLoader<T> extends StatefulWidget {
  const CachedLoader({super.key, required this.cacheKey, required this.load, required this.builder});
  final String cacheKey;
  final Future<T> Function() load;
  final Widget Function(BuildContext, T, Future<void> Function() reload) builder;
  @override
  State<CachedLoader<T>> createState() => _CachedLoaderState<T>();
}

class _CachedLoaderState<T> extends State<CachedLoader<T>> {
  T? _data;
  Object? _error;
  DateTime? _savedAt;
  bool _loading = true;

  @override
  void initState() { super.initState(); _start(); }

  @override
  void didUpdateWidget(covariant CachedLoader<T> old) {
    super.didUpdateWidget(old);
    if (old.cacheKey != widget.cacheKey) { _data = null; _start(); }
  }

  Future<File?> _file() async {
    if (kIsWeb) return null;
    final dir = await getApplicationSupportDirectory();
    final safe = widget.cacheKey.replaceAll(RegExp(r'[^A-Za-z0-9_-]'), '_');
    return File('${dir.path}/cache_$safe.json');
  }

  Future<void> _start() async {
    try {
      final f = await _file();
      if (_data == null && f != null && await f.exists()) {
        final j = jsonDecode(await f.readAsString()) as Map<String, dynamic>;
        if (mounted) setState(() { _data = j['data'] as T; _savedAt = DateTime.tryParse(j['at'] as String); });
      }
    } catch (_) {}
    await reload();
  }

  Future<void> reload() async {
    setState(() { _loading = true; _error = null; });
    try {
      final d = await widget.load();
      if (!mounted) return;
      setState(() { _data = d; _savedAt = null; _loading = false; });
      try {
        final f = await _file();
        await f?.writeAsString(jsonEncode({'at': DateTime.now().toIso8601String(), 'data': d}));
      } catch (_) {}
    } catch (e) {
      if (mounted) setState(() { _error = e; _loading = false; });
    }
  }

  @override
  Widget build(BuildContext context) {
    if (_data == null) {
      if (_loading) return const SkeletonList();
      return ListView(children: [
        EmptyView(icon: Icons.cloud_off_rounded, title: 'Yüklenemedi', text: _error is ApiError ? _error.toString() : 'Bağlantınızı kontrol edin.', accent: Accent.ticket(context)),
        Center(child: OutlinedButton.icon(onPressed: reload, icon: const Icon(Icons.refresh), label: const Text('Tekrar dene'))),
      ]);
    }
    final stale = _error != null && _savedAt != null;
    return Column(children: [
      if (stale) Material(color: context.c.warningSoft, child: ListTile(dense: true, leading: Icon(Icons.cloud_off_rounded, color: context.c.warning),
          title: Text('Çevrimdışı · son güncelleme ${DateFormat('dd.MM HH:mm').format(_savedAt!)}', style: TextStyle(color: context.c.text, fontWeight: FontWeight.w600)),
          trailing: TextButton(onPressed: reload, child: const Text('Yenile')))),
      if (_loading) const LinearProgressIndicator(minHeight: 2),
      Expanded(child: RefreshIndicator(onRefresh: reload, child: widget.builder(context, _data as T, reload))),
    ]);
  }
}

// ---------------------------------------------------------------- files

/// A file the user picked: a photo (made smaller on the phone) or a PDF.
class PickedDocument {
  const PickedDocument(this.name, this.bytes);
  final String name;
  final Uint8List bytes;
  bool get isPdf => name.toLowerCase().endsWith('.pdf');
}

/// 15.12.2026: a receipt or a bill from the camera, the gallery or a PDF (bank apps and e-invoices give PDFs).
/// Photos are scaled to at most 2000 px and compressed, so a receipt takes some 200–400 KB on the server.
Future<PickedDocument?> pickDocument(BuildContext context, {String title = 'Belge ekle', int maxBytes = 5 * 1024 * 1024}) async {
  final source = await showModalBottomSheet<String>(context: context, showDragHandle: true, builder: (c) => SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
    Padding(padding: const EdgeInsets.fromLTRB(20, 0, 20, 8), child: Align(alignment: Alignment.centerLeft, child: Text(title, style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w800)))),
    ListTile(leading: const Icon(Icons.photo_camera_rounded), title: const Text('Fotoğraf çek'), onTap: () => Navigator.pop(c, 'camera')),
    ListTile(leading: const Icon(Icons.photo_library_rounded), title: const Text('Galeriden seç'), onTap: () => Navigator.pop(c, 'gallery')),
    ListTile(leading: const Icon(Icons.picture_as_pdf_rounded), title: const Text('PDF seç'), subtitle: const Text('Bankanın ya da e-faturanın PDF’i'), onTap: () => Navigator.pop(c, 'pdf')),
  ])));
  if (source == null) return null;
  PickedDocument? doc;
  if (source == 'pdf') {
    final f = await fs.openFile(acceptedTypeGroups: const [fs.XTypeGroup(label: 'PDF', extensions: ['pdf'], mimeTypes: ['application/pdf'])]);
    if (f != null) doc = PickedDocument(f.name.toLowerCase().endsWith('.pdf') ? f.name : '${f.name}.pdf', await f.readAsBytes());
  } else {
    final x = await ImagePicker().pickImage(source: source == 'camera' ? ImageSource.camera : ImageSource.gallery, imageQuality: 70, maxWidth: 2000, maxHeight: 2000);
    if (x != null) doc = PickedDocument(x.name.toLowerCase().endsWith('.png') ? x.name : '${x.name.split('.').first}.jpg', await x.readAsBytes());
  }
  if (doc != null && doc.bytes.length > maxBytes) {
    if (context.mounted) toast(context, 'Dosya ${maxBytes ~/ (1024 * 1024)} MB’tan büyük; daha küçük bir dosya seçin.', error: true);
    return null;
  }
  return doc;
}

/// Hands a file (Excel, PDF) to the phone's share sheet: WhatsApp, e-mail, Drive…
/// The extension a file needs, from its first bytes (a receipt may be a PDF or a photo).
String sniffExtension(Uint8List b) {
  if (b.length >= 4 && b[0] == 0x25 && b[1] == 0x50 && b[2] == 0x44 && b[3] == 0x46) return '.pdf';
  if (b.length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return '.jpg';
  if (b.length >= 4 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return '.png';
  return '';
}

Future<void> shareFile(BuildContext context, Future<Uint8List> Function() bytes, String fileName) async {
  try {
    final b = await bytes();
    final name = fileName.contains('.') ? fileName : '$fileName${sniffExtension(b)}';
    final mime = name.endsWith('.pdf') ? 'application/pdf' : name.endsWith('.jpg') ? 'image/jpeg' : name.endsWith('.png') ? 'image/png'
        : name.endsWith('.xlsx') ? 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
        : name.endsWith('.zip') ? 'application/zip' : 'application/octet-stream';
    await Share.shareXFiles([XFile.fromData(b, name: name, mimeType: mime)], fileNameOverrides: [name]);
  } on ApiError catch (e) {
    if (context.mounted) toast(context, e.message, error: true);
  }
}

/// Asks before something that cannot be undone; true = go on.
Future<bool> confirm(BuildContext context, String title, String text, {String ok = 'Onayla', bool danger = false}) async =>
    await showDialog<bool>(context: context, builder: (c) => AlertDialog(
      title: Text(title), content: Text(text),
      actions: [
        TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Vazgeç')),
        FilledButton(style: danger ? FilledButton.styleFrom(backgroundColor: c.c.danger) : null, onPressed: () => Navigator.pop(c, true), child: Text(ok)),
      ])) ?? false;

/// An amount in kuruş, right-aligned digits of equal width; red when [danger].
class MoneyText extends StatelessWidget {
  const MoneyText(this.text, {super.key, this.danger = false, this.size = 15, this.weight = FontWeight.w800});
  final String text;
  final bool danger;
  final double size;
  final FontWeight weight;
  @override
  Widget build(BuildContext context) => Text(text, textAlign: TextAlign.right,
      style: TextStyle(fontSize: size, fontWeight: weight, color: danger ? context.c.danger : context.c.text, fontFeatures: const [FontFeature.tabularFigures()]));
}
