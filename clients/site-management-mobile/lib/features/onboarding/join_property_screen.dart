import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../core/auth/session_provider.dart';
import '../../core/widgets/sm_widgets.dart';

class JoinPropertyScreen extends ConsumerStatefulWidget {
  const JoinPropertyScreen({super.key});

  @override
  ConsumerState<JoinPropertyScreen> createState() => _JoinPropertyScreenState();
}

class _JoinPropertyScreenState extends ConsumerState<JoinPropertyScreen> {
  final _joinCodeCtrl = TextEditingController();
  final _blockCtrl = TextEditingController();
  final _unitCtrl = TextEditingController();
  final _noteCtrl = TextEditingController();
  int _requestedRole = 5; // 5 Kiracı, 4 Mülk Sahibi
  bool _submitting = false;
  bool _sent = false;

  @override
  void dispose() {
    _joinCodeCtrl.dispose();
    _blockCtrl.dispose();
    _unitCtrl.dispose();
    _noteCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_joinCodeCtrl.text.trim().isEmpty || _unitCtrl.text.trim().isEmpty) {
      showSmToast(context, 'Site kodu ve daire numarası zorunludur.');
      return;
    }
    setState(() => _submitting = true);
    await ref.read(sessionProvider.notifier).submitJoinRequest(
          joinCode: _joinCodeCtrl.text,
          blockName: _blockCtrl.text,
          unitNumber: _unitCtrl.text,
          requestedRole: _requestedRole,
          note: _noteCtrl.text,
        );
    if (!mounted) return;
    setState(() {
      _submitting = false;
      _sent = true;
    });
    showSmToast(context, 'Katılım talebiniz Site Yöneticisinin onayına gönderildi.');
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Bina / Sitenize Katılın')),
      body: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(20),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              if (_sent)
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(20),
                    child: Column(
                      children: [
                        Icon(Icons.hourglass_top_rounded, size: 48, color: Theme.of(context).colorScheme.primary),
                        const SizedBox(height: 10),
                        Text('Talebiniz Site Yöneticisine İletildi',
                            textAlign: TextAlign.center, style: Theme.of(context).textTheme.titleLarge),
                        const SizedBox(height: 6),
                        const Text(
                          'Site Yöneticisi onayladığında dairenize ait aidat, duyuru ve QR ekranları otomatik açılacaktır.',
                          textAlign: TextAlign.center,
                        ),
                      ],
                    ),
                  ),
                )
              else
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(20),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Text('Mevcut Siteye / Binaya Katıl', style: Theme.of(context).textTheme.titleLarge),
                        const SizedBox(height: 4),
                        Text(
                          'Yöneticinizden aldığınız Site Kodu ile katılım talebi gönderin; talebiniz doğrudan Site Yöneticisinin onayına düşer.',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 16),
                        TextField(
                          controller: _joinCodeCtrl,
                          textCapitalization: TextCapitalization.characters,
                          decoration: const InputDecoration(labelText: 'Site Kodu (Örn. PALMIY-4821) *', prefixIcon: Icon(Icons.qr_code_rounded)),
                        ),
                        const SizedBox(height: 12),
                        Row(
                          children: [
                            Expanded(
                              child: TextField(
                                controller: _blockCtrl,
                                decoration: const InputDecoration(labelText: 'Blok (Varsa)'),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: TextField(
                                controller: _unitCtrl,
                                decoration: const InputDecoration(labelText: 'Daire No *'),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        SegmentedButton<int>(
                          segments: const [
                            ButtonSegment(value: 5, label: Text('Kiracı')),
                            ButtonSegment(value: 4, label: Text('Mülk Sahibi')),
                          ],
                          selected: {_requestedRole},
                          onSelectionChanged: (s) => setState(() => _requestedRole = s.first),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: _noteCtrl,
                          decoration: const InputDecoration(labelText: 'Yöneticiye Not (Opsiyonel)'),
                        ),
                        const SizedBox(height: 16),
                        FilledButton(
                          onPressed: _submitting ? null : _submit,
                          child: Text(_submitting ? 'Gönderiliyor…' : 'Katılım Talebi Gönder'),
                        ),
                      ],
                    ),
                  ),
                ),
              const SizedBox(height: 16),
              OutlinedButton.icon(
                onPressed: () => context.go('/app'),
                icon: const Icon(Icons.apartment_rounded),
                label: const Text('Yeni Bina / Site Kur veya Önizlemeye Geç'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
