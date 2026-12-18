import 'dart:io';
import 'dart:typed_data';

import 'package:file_selector/file_selector.dart' as fs;
import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_cropper/image_cropper.dart';
import 'package:image_picker/image_picker.dart';
import 'package:path_provider/path_provider.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/format.dart';
import '../../core/session.dart';
import '../../ui/kit.dart';
import '../../ui/widgets.dart';

/// 16.12.2026: the site's own bills (Ödenecekler) on the phone: a photo, a PDF or an e-invoice XML is read on the server (QR code, text,
/// OCR; no AI) into a form the manager confirms. Without a connection the bill waits on the phone and is sent later.

// ---------------------------------------------------------------- pure helpers (tested)

/// The form a scan fills; uncertain fields are marked for the manager to check.
class BillForm {
  BillForm({this.fileId, this.payee = '', this.category = '', this.title = '', this.amount = '', this.dueDate, this.invoiceNumber = '',
      this.uncertain = const {}, this.source = 'none', this.message, this.knownVendor = false, this.duplicate = false});

  factory BillForm.fromScan(Json s) => BillForm(
        fileId: s['fileId'] as String?,
        payee: (s['payeeName'] as String?) ?? '',
        category: (s['category'] as String?) ?? '',
        title: (s['title'] as String?) ?? '',
        amount: s['amountMinorUnits'] == null ? '' : moneyInput(s['amountMinorUnits'] as int),
        dueDate: s['dueDate'] as String?,
        invoiceNumber: (s['invoiceNumber'] as String?) ?? '',
        uncertain: ((s['uncertain'] as List?) ?? const []).cast<String>().toSet(),
        source: (s['source'] as String?) ?? 'none',
        message: s['message'] as String?,
        knownVendor: s['knownVendor'] == true,
        duplicate: s['duplicatePayableId'] != null,
      );

  final String? fileId;
  String payee, category, title, amount, invoiceNumber;
  String? dueDate;
  final Set<String> uncertain;
  final String source;
  final String? message;
  final bool knownVendor, duplicate;

  bool warn(String field) => uncertain.contains(field);

  /// What the manager is told about where the values came from.
  String get sourceText {
    if (source.contains('xml')) return 'e-Fatura XML dosyasından okundu';
    if (source.contains('qr')) return 'Faturanın karekodundan okundu';
    if (source.contains('pdf')) return 'PDF faturanın yazısından okundu';
    if (source.contains('ocr')) return 'Fotoğraftaki yazıdan okundu';
    return 'Dosya eklendi';
  }

  /// The request body, or a message saying what is missing.
  (Json?, String?) toRequest() {
    final minor = parseMoneyInput(amount);
    if (payee.trim().isEmpty || category.trim().isEmpty || minor == null || minor <= 0 || dueDate == null) {
      return (null, 'Kime, gider türü, tutar ve son ödeme tarihi zorunludur.');
    }
    return ({
      'payeeName': payee.trim(), 'category': category.trim(), 'title': title.trim().isEmpty ? category.trim() : title.trim(),
      'amountMinorUnits': minor, 'dueDate': dueDate, 'invoiceNumber': invoiceNumber.trim().isEmpty ? null : invoiceNumber.trim(), 'note': null,
      if (fileId != null) 'fileIds': [fileId],
    }, null);
  }
}

/// 3600,00 for 360000 kuruş (what a Turkish keyboard types back).
String moneyInput(int minor) {
  final lira = minor ~/ 100, kurus = (minor % 100).toString().padLeft(2, '0');
  return '$lira,$kurus';
}

/// "3.600,00", "3600,5", "3600" → kuruş; null when not a number.
int? parseMoneyInput(String text) {
  var t = text.trim().replaceAll(' ', '').replaceAll('₺', '').replaceAll('TL', '');
  if (t.isEmpty) return null;
  // "1.500" is one thousand five hundred (Turkish thousands), "1.50" is one and a half.
  if (t.contains(',')) {
    t = t.replaceAll('.', '').replaceAll(',', '.');
  } else if (RegExp(r'^\d{1,3}(\.\d{3})+$').hasMatch(t)) {
    t = t.replaceAll('.', '');
  }
  final v = double.tryParse(t);
  return v == null ? null : (v * 100).round();
}

/// 2026-12-16 for a day (what the API takes).
String isoDate(DateTime d) => '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';

/// "3 gün kaldı", "Bugün", "2 gün gecikti".
String dueText(int daysToDue) => daysToDue < 0 ? '${-daysToDue} gün gecikti' : daysToDue == 0 ? 'Bugün' : daysToDue == 1 ? 'Yarın' : '$daysToDue gün kaldı';

String statusText(Json p) => switch (p['status']) {
      'paid' => 'Ödendi',
      'partial' => 'Kısmen ödendi',
      'cancelled' => 'İptal',
      _ => p['isOverdue'] == true ? 'Gecikti' : 'Ödenecek',
    };

/// A bill picked while offline, kept in the app's folder until it is sent.
class PendingBills {
  PendingBills(this.dir);
  final Directory dir;

  static Future<PendingBills> open() async {
    final base = await getApplicationDocumentsDirectory();
    final dir = Directory('${base.path}/bekleyen-faturalar');
    if (!await dir.exists()) await dir.create(recursive: true);
    return PendingBills(dir);
  }

  Future<List<File>> list() async => (await dir.list().toList()).whereType<File>().toList()..sort((a, b) => a.path.compareTo(b.path));

  /// The file name keeps the order and the original name: 1734350000000__fatura.jpg.
  Future<File> add(String name, Uint8List bytes) async {
    final safe = name.replaceAll(RegExp(r'[^A-Za-z0-9._-]'), '_');
    return File('${dir.path}/${DateTime.now().millisecondsSinceEpoch}__$safe').writeAsBytes(bytes, flush: true);
  }

  static String originalName(File f) {
    final name = f.uri.pathSegments.last;
    final i = name.indexOf('__');
    return i < 0 ? name : name.substring(i + 2);
  }
}

/// No answer from the server at all (no connection), as opposed to an error message from it.
bool isOffline(Object e) => e is ApiError && e.status == null || e is SocketException;

// ---------------------------------------------------------------- screen

/// A bill shared from another app (WhatsApp, e-mail → "Paylaş → Site Takip"), waiting for the Ödenecekler screen to read it.
final sharedBill = ValueNotifier<(String, Uint8List)?>(null);

class PayablesScreen extends ConsumerStatefulWidget {
  const PayablesScreen({super.key});
  @override
  ConsumerState<PayablesScreen> createState() => _PayablesState();
}

class _PayablesState extends ConsumerState<PayablesScreen> {
  String _tab = 'open';
  int _v = 0;
  bool _busy = false;
  List<File> _pending = const [];
  List<String> _categories = const [];

  @override
  void initState() {
    super.initState();
    _loadPending();
    ref.read(apiProvider).get(ref.read(apiProvider).p('/expense-categories')).then((c) {
      if (mounted) setState(() => _categories = (c as List).cast<Json>().where((x) => x['isHidden'] != true).map((x) => x['name'] as String).toList());
    }).catchError((_) {});
    sharedBill.addListener(_takeShared);
    WidgetsBinding.instance.addPostFrameCallback((_) => _takeShared());
  }

  @override
  void dispose() {
    sharedBill.removeListener(_takeShared);
    super.dispose();
  }

  void _takeShared() {
    final shared = sharedBill.value;
    if (shared == null || !mounted || !ref.read(sessionProvider).isManager) return;
    sharedBill.value = null;
    _scan(shared.$1, shared.$2);
  }

  Future<void> _loadPending() async {
    final p = await (await PendingBills.open()).list();
    if (mounted) setState(() => _pending = p);
  }

  @override
  Widget build(BuildContext context) {
    final api = ref.read(apiProvider);
    final manager = ref.watch(sessionProvider).isManager;
    return Scaffold(
      appBar: AppBar(title: const Text('Ödenecekler'), actions: [
        if (manager) IconButton(tooltip: 'Elle ekle', icon: const Icon(Icons.edit_note_rounded), onPressed: () => _form(BillForm())),
      ]),
      floatingActionButton: manager ? FloatingActionButton.extended(onPressed: _busy ? null : _pick,
          icon: _busy ? const SizedBox(width: 20, height: 20, child: CircularProgressIndicator(strokeWidth: 2.4)) : const Icon(Icons.document_scanner_rounded),
          label: Text(_busy ? 'Okunuyor…' : 'Fatura ekle')) : null,
      body: Column(children: [
        if (_pending.isNotEmpty) MaterialBanner(
          leading: Icon(Icons.cloud_upload_rounded, color: context.c.warning),
          content: Text('${_pending.length} fatura gönderilmeyi bekliyor (bağlantı yoktu).'),
          actions: [TextButton(onPressed: _busy ? null : _sendPending, child: const Text('Gönder'))],
        ),
        Padding(padding: const EdgeInsets.fromLTRB(16, 8, 16, 4), child: SegmentedButton<String>(
          segments: const [ButtonSegment(value: 'open', label: Text('Ödenecek')), ButtonSegment(value: 'paid', label: Text('Ödendi')), ButtonSegment(value: 'all', label: Text('Tümü'))],
          selected: {_tab}, onSelectionChanged: (s) => setState(() => _tab = s.first),
        )),
        // 18.12.2026: unpaid bills come whole (their count and total sit on top); paid history loads 50 at a time.
        Expanded(child: PagedLoader(
          key: ValueKey('$_v$_tab'),
          pageSize: _tab == 'open' ? 1000 : 50,
          load: (skip, take) async => await api.get(api.p('/payables'), query: {'status': _tab, 'skip': skip, 'take': take}) as List,
          builder: (context, list, more, reload) {
            final rows = list.cast<Json>();
            if (rows.isEmpty) {
              return ListView(children: [EmptyView(icon: Icons.event_available_rounded, title: _tab == 'open' ? 'Ödenecek bir şey yok' : 'Kayıt yok',
                  text: manager ? 'Faturanın fotoğrafını çekin ya da PDF’ini seçin; son ödeme gününden önce hatırlatılır.' : null, accent: Accent.finance(context))]);
            }
            final open = rows.where((p) => p['status'] == 'open' || p['status'] == 'partial');
            final total = open.fold<int>(0, (s, p) => s + (p['remainingMinorUnits'] as int));
            return ListView(padding: const EdgeInsets.fromLTRB(16, 4, 16, 96), children: [
              if (_tab != 'paid') Padding(padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 4), child: Row(children: [
                Text('${open.length} ödenecek', style: TextStyle(color: context.c.text3, fontWeight: FontWeight.w600)), const Spacer(), MoneyText(money(total)),
              ])),
              for (final p in rows) Card(child: ListTile(
                leading: IconTile(p['status'] == 'paid' ? Icons.task_alt_rounded : Icons.event_note_rounded,
                    p['isOverdue'] == true ? Accent.ticket(context) : Accent.finance(context), size: 40),
                title: Text(p['payeeName'] as String, style: const TextStyle(fontWeight: FontWeight.w700)),
                subtitle: Text([p['title'], date(p['dueDate'] as String),
                  if (p['status'] == 'open' || p['status'] == 'partial') dueText(p['daysToDue'] as int) else statusText(p),
                  if (((p['files'] as List?) ?? const []).isNotEmpty) '📎'].join(' · '),
                    style: TextStyle(color: p['isOverdue'] == true ? context.c.danger : null)),
                trailing: MoneyText(money((p['status'] == 'paid' ? p['amountMinorUnits'] : p['remainingMinorUnits']) as int)),
                onTap: () => _open(p),
              )),
              if (more != null) more,
            ]);
          },
        )),
      ]),
    );
  }

  /// Camera (with cropping), gallery, PDF or e-invoice XML.
  Future<void> _pick() async {
    final source = await showModalBottomSheet<String>(context: context, showDragHandle: true, builder: (c) => SafeArea(child: Column(mainAxisSize: MainAxisSize.min, children: [
      const Padding(padding: EdgeInsets.fromLTRB(20, 0, 20, 8), child: Align(alignment: Alignment.centerLeft,
          child: Text('Fatura ekle', style: TextStyle(fontSize: 17, fontWeight: FontWeight.w800)))),
      ListTile(leading: const Icon(Icons.photo_camera_rounded), title: const Text('Fotoğraf çek'), subtitle: const Text('Faturayı düz bir yere koyup tamamını çekin'),
          onTap: () => Navigator.pop(c, 'camera')),
      ListTile(leading: const Icon(Icons.photo_library_rounded), title: const Text('Galeriden seç'), onTap: () => Navigator.pop(c, 'gallery')),
      ListTile(leading: const Icon(Icons.picture_as_pdf_rounded), title: const Text('PDF ya da e-fatura XML seç'), subtitle: const Text('E-postayla gelen fatura'),
          onTap: () => Navigator.pop(c, 'file')),
    ])));
    if (source == null) return;
    String? name;
    Uint8List? bytes;
    if (source == 'file') {
      final f = await fs.openFile(acceptedTypeGroups: const [
        fs.XTypeGroup(label: 'Fatura', extensions: ['pdf', 'xml'], mimeTypes: ['application/pdf', 'application/xml', 'text/xml']),
      ]);
      if (f != null) { name = f.name; bytes = await f.readAsBytes(); }
    } else {
      final x = await ImagePicker().pickImage(source: source == 'camera' ? ImageSource.camera : ImageSource.gallery, imageQuality: 85, maxWidth: 2400, maxHeight: 2400);
      if (x == null) return;
      // Cropping to the paper and turning it upright helps reading; skipping it keeps the photo as it is.
      final cropped = await ImageCropper().cropImage(sourcePath: x.path, compressQuality: 85, uiSettings: [
        AndroidUiSettings(toolbarTitle: 'Faturayı kırpın', lockAspectRatio: false, initAspectRatio: CropAspectRatioPreset.original),
        IOSUiSettings(title: 'Faturayı kırpın', aspectRatioLockEnabled: false),
      ]);
      name = 'fatura.jpg';
      bytes = cropped != null ? await cropped.readAsBytes() : await x.readAsBytes();
    }
    if (bytes == null || name == null) return;
    if (bytes.length > 10 * 1024 * 1024) {
      if (mounted) toast(context, 'Dosya 10 MB’tan büyük; daha küçük bir dosya seçin.', error: true);
      return;
    }
    await _scan(name, bytes);
  }

  /// Sends the file to be read; without a connection it waits on the phone.
  Future<void> _scan(String name, Uint8List bytes, {File? pending}) async {
    final api = ref.read(apiProvider);
    setState(() => _busy = true);
    try {
      final s = await api.upload(api.p('/payables/scan'), 'file', bytes, name) as Json;
      if (pending != null) await pending.delete();
      await _loadPending();
      if (mounted) setState(() => _busy = false);
      if (mounted) await _form(BillForm.fromScan(s));
    } catch (e) {
      if (mounted) setState(() => _busy = false);
      if (isOffline(e) && pending == null) {
        await (await PendingBills.open()).add(name, bytes);
        await _loadPending();
        if (mounted) toast(context, 'Bağlantı yok; fatura telefonda bekliyor. Bağlanınca “Gönder”e basın.');
      } else if (mounted) {
        toast(context, e is ApiError ? e.message : 'Fatura gönderilemedi.', error: true);
      }
    }
  }

  Future<void> _sendPending() async {
    for (final f in List<File>.from(_pending)) {
      if (!mounted) return;
      await _scan(PendingBills.originalName(f), await f.readAsBytes(), pending: f);
      if (_pending.contains(f)) return; // still offline
    }
  }

  /// The confirmation form (also for a payable typed by hand).
  Future<void> _form(BillForm form) async {
    final api = ref.read(apiProvider);
    List<Json> accounts = const [];
    try { accounts = ((await api.get(api.p('/accounts'))) as List).cast<Json>().where((a) => a['isActive'] == true).toList(); } catch (_) {}
    if (!mounted) return;
    final payee = TextEditingController(text: form.payee), title = TextEditingController(text: form.title),
        amount = TextEditingController(text: form.amount), number = TextEditingController(text: form.invoiceNumber);
    var category = form.category;
    var due = form.dueDate;
    var paid = false;
    String? account = accounts.firstOrNull?['id'] as String?;
    InputDecoration deco(String label, String field) => InputDecoration(labelText: label,
        helperText: form.warn(field) ? 'Faturayla karşılaştırın' : null,
        helperStyle: TextStyle(color: context.c.warning, fontWeight: FontWeight.w700),
        enabledBorder: form.warn(field) ? OutlineInputBorder(borderSide: BorderSide(color: context.c.warning, width: 1.6)) : null);
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text(form.fileId == null ? 'Ödenecek ekle' : 'Faturadan ödenecek', style: Theme.of(c).textTheme.titleLarge),
        if (form.fileId != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text(
            [form.sourceText, if (form.knownVendor) 'tanınan firma', if (form.message != null) form.message!].join(' · '),
            style: TextStyle(color: form.uncertain.isEmpty && form.message == null ? c.c.success : c.c.warning, fontWeight: FontWeight.w600))),
        if (form.duplicate) Padding(padding: const EdgeInsets.only(top: 6), child: Text('Bu fatura daha önce eklenmiş (aynı fatura no).',
            style: TextStyle(color: c.c.danger, fontWeight: FontWeight.w700))),
        const SizedBox(height: 12),
        TextField(controller: payee, decoration: deco('Kime ödenecek', 'payeeName'), textCapitalization: TextCapitalization.words),
        const SizedBox(height: 10),
        Autocomplete<String>(
          initialValue: TextEditingValue(text: category),
          optionsBuilder: (v) => _categories.where((x) => x.toLowerCase().contains(v.text.toLowerCase())),
          onSelected: (v) => category = v,
          fieldViewBuilder: (c2, ctl, focus, _) => TextField(controller: ctl, focusNode: focus, onChanged: (v) => category = v,
              decoration: const InputDecoration(labelText: 'Gider türü')),
        ),
        const SizedBox(height: 10),
        TextField(controller: amount, decoration: deco('Tutar (₺)', 'amount'), keyboardType: const TextInputType.numberWithOptions(decimal: true)),
        const SizedBox(height: 10),
        TextField(controller: title, decoration: const InputDecoration(labelText: 'Ne için')),
        const SizedBox(height: 10),
        InkWell(onTap: () async {
          final d = await showDatePicker(context: c, initialDate: due == null ? DateTime.now() : DateTime.parse(due!), firstDate: DateTime(2020), lastDate: DateTime(2100));
          if (d != null) set(() => due = isoDate(d));
        }, child: InputDecorator(decoration: deco('Son ödeme tarihi', 'dueDate'), child: Text(due == null ? 'Seçin' : date(due!)))),
        const SizedBox(height: 10),
        TextField(controller: number, decoration: deco('Fatura no (isteğe bağlı)', 'invoiceNumber')),
        SwitchListTile(contentPadding: EdgeInsets.zero, value: paid, onChanged: (v) => set(() => paid = v),
            title: const Text('Ödendi; gider olarak da yaz'), subtitle: const Text('Bugünün tarihiyle; fatura gidere eklenir')),
        if (paid && accounts.length > 1) DropdownButtonFormField<String>(initialValue: account, decoration: const InputDecoration(labelText: 'Ödendiği hesap'),
            items: [for (final a in accounts) DropdownMenuItem(value: a['id'] as String, child: Text(a['name'] as String, overflow: TextOverflow.ellipsis))],
            onChanged: (v) => account = v),
        const SizedBox(height: 12),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Kaydet')),
      ])),
    )));
    if (ok != true || !mounted) return;
    form
      ..payee = payee.text
      ..category = category
      ..title = title.text
      ..amount = amount.text
      ..invoiceNumber = number.text
      ..dueDate = due;
    final (body, problem) = form.toRequest();
    if (body == null) { toast(context, problem!, error: true); return _form(form); }
    try {
      final created = await api.post(api.p('/payables'), body) as Json;
      if (paid && account != null) {
        await api.post(api.p('/payables/${created['id']}/pay'), {
          'financialAccountId': account, 'amountMinorUnits': body['amountMinorUnits'], 'paidOn': isoDate(DateTime.now()), 'hasDocument': false, 'noDocumentReason': null});
      }
      if (mounted) { toast(context, paid ? 'Kaydedildi ve ödendi.' : 'Kaydedildi; son ödeme gününden 3 gün önce hatırlatılır.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }

  Future<void> _open(Json p) async {
    final api = ref.read(apiProvider);
    final manager = ref.read(sessionProvider).isManager;
    final files = ((p['files'] as List?) ?? const []).cast<Json>();
    final open = p['status'] == 'open' || p['status'] == 'partial';
    await showModalBottomSheet(context: context, showDragHandle: true, isScrollControlled: true, builder: (c) => SafeArea(child: ListView(
      shrinkWrap: true, padding: const EdgeInsets.fromLTRB(20, 0, 20, 20), children: [
      Text(p['payeeName'] as String, style: Theme.of(c).textTheme.titleLarge),
      Text('${p['title']} · ${p['category']}', style: TextStyle(color: c.c.text3)),
      const SizedBox(height: 6),
      Text('Son ödeme ${date(p['dueDate'] as String)} · ${statusText(p)} · ${money(p['amountMinorUnits'] as int)}'
          '${open && (p['paidMinorUnits'] as int) > 0 ? ' (kalan ${money(p['remainingMinorUnits'] as int)})' : ''}'),
      if (p['invoiceNumber'] != null) Text('Fatura no ${p['invoiceNumber']}', style: TextStyle(color: c.c.text3)),
      const SizedBox(height: 8),
      for (final d in files) ListTile(contentPadding: EdgeInsets.zero,
          leading: Icon((d['contentType'] as String) == 'application/pdf' ? Icons.picture_as_pdf_rounded
              : (d['contentType'] as String) == 'application/xml' ? Icons.code_rounded : Icons.image_rounded),
          title: Text(d['fileName'] as String), trailing: const Icon(Icons.ios_share_rounded),
          onTap: () => shareFile(c, () => api.bytes(api.p('/payables/files/${d['id']}')), d['fileName'] as String)),
      if (manager && open) ...[
        const SizedBox(height: 8),
        FilledButton.icon(onPressed: () async { Navigator.pop(c); await _pay(p); }, icon: const Icon(Icons.payments_rounded), label: const Text('Öde')),
        OutlinedButton.icon(onPressed: () async {
          Navigator.pop(c);
          final doc = await pickDocument(context, title: 'Fatura dosyası ekle', maxBytes: 10 * 1024 * 1024);
          if (doc == null) return;
          try {
            await api.upload(api.p('/payables/${p['id']}/files'), 'file', doc.bytes, doc.name);
            if (mounted) { toast(context, 'Dosya eklendi.'); setState(() => _v++); }
          } on ApiError catch (e) { if (mounted) toast(context, e.message, error: true); }
        }, icon: const Icon(Icons.attach_file_rounded), label: const Text('Fatura dosyası ekle')),
      ],
    ])));
  }

  Future<void> _pay(Json p) async {
    final api = ref.read(apiProvider);
    List<Json> accounts = const [];
    try { accounts = ((await api.get(api.p('/accounts'))) as List).cast<Json>().where((a) => a['isActive'] == true).toList(); } catch (_) {}
    if (!mounted) return;
    final amount = TextEditingController(text: moneyInput(p['remainingMinorUnits'] as int));
    String? account = accounts.firstOrNull?['id'] as String?;
    var day = DateTime.now();
    final ok = await showModalBottomSheet<bool>(context: context, isScrollControlled: true, showDragHandle: true, builder: (c) => StatefulBuilder(builder: (c, set) => Padding(
      padding: EdgeInsets.fromLTRB(20, 0, 20, MediaQuery.of(c).viewInsets.bottom + 20),
      child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
        Text('Öde: ${p['payeeName']}', style: Theme.of(c).textTheme.titleLarge),
        Text('Kalan ${money(p['remainingMinorUnits'] as int)}; bir kısmını da ödeyebilirsiniz.', style: TextStyle(color: c.c.text3)),
        const SizedBox(height: 12),
        TextField(controller: amount, decoration: const InputDecoration(labelText: 'Ödenen tutar (₺)'), keyboardType: const TextInputType.numberWithOptions(decimal: true)),
        const SizedBox(height: 10),
        InkWell(onTap: () async {
          final d = await showDatePicker(context: c, initialDate: day, firstDate: DateTime(2020), lastDate: DateTime.now());
          if (d != null) set(() => day = d);
        }, child: InputDecorator(decoration: const InputDecoration(labelText: 'Ödeme tarihi'), child: Text(date(isoDate(day))))),
        if (accounts.length > 1) ...[const SizedBox(height: 10), DropdownButtonFormField<String>(initialValue: account,
            decoration: const InputDecoration(labelText: 'Ödendiği hesap'),
            items: [for (final a in accounts) DropdownMenuItem(value: a['id'] as String, child: Text(a['name'] as String, overflow: TextOverflow.ellipsis))],
            onChanged: (v) => account = v)],
        const SizedBox(height: 12),
        FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Ödendi olarak kaydet')),
      ]),
    )));
    if (ok != true || !mounted) return;
    final minor = parseMoneyInput(amount.text);
    if (minor == null || minor <= 0 || account == null) { toast(context, 'Tutarı ve hesabı kontrol edin.', error: true); return; }
    try {
      final r = await api.post(api.p('/payables/${p['id']}/pay'), {
        'financialAccountId': account, 'amountMinorUnits': minor, 'paidOn': isoDate(day), 'hasDocument': false, 'noDocumentReason': null}) as Json;
      if (mounted) { toast(context, r['status'] == 'paid' ? 'Ödendi; gider yazıldı.' : 'Ödeme yazıldı; ${money(r['remainingMinorUnits'] as int)} kaldı.'); setState(() => _v++); }
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
  }
}
