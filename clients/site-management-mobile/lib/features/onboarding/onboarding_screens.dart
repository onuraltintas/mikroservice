import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

class CompleteProfileScreen extends ConsumerStatefulWidget {
  const CompleteProfileScreen({super.key});
  @override
  ConsumerState<CompleteProfileScreen> createState() => _CompleteProfileState();
}

class _CompleteProfileState extends ConsumerState<CompleteProfileScreen> {
  late final _name = TextEditingController(text: ref.read(sessionProvider).profile?['fullName'] as String? ?? '');
  final _phone = TextEditingController();
  bool _kvkk = false, _busy = false;

  @override
  Widget build(BuildContext context) => Scaffold(
        appBar: AppBar(title: const Text('Profilinizi tamamlayın')),
        body: ListView(padding: const EdgeInsets.all(20), children: [
          Text('Adınız site yönetimine bu şekilde görünür. Telefonunuz yalnız yönetimle paylaşılır.', style: TextStyle(color: context.c.text3)),
          const SizedBox(height: 16),
          TextField(controller: _name, decoration: const InputDecoration(labelText: 'Ad soyad')),
          const SizedBox(height: 12),
          TextField(controller: _phone, keyboardType: TextInputType.phone, decoration: const InputDecoration(labelText: 'Cep telefonu')),
          CheckboxListTile(value: _kvkk, onChanged: (v) => setState(() => _kvkk = v ?? false), contentPadding: EdgeInsets.zero, controlAffinity: ListTileControlAffinity.leading,
              title: const Text('KVKK aydınlatma metnini okudum; verilerimin site yönetimi için işlenmesini kabul ediyorum.', style: TextStyle(fontSize: 14))),
          FilledButton(
            onPressed: _busy || !_kvkk || _name.text.trim().isEmpty ? null : () async {
              setState(() => _busy = true);
              try { await ref.read(sessionProvider.notifier).completeProfile(_name.text, _phone.text); }
              on ApiError catch (e) { if (!context.mounted) return; setState(() => _busy = false); toast(context, e.message, error: true); }
            },
            child: const Text('Kaydet ve devam et')),
        ]),
      );
}

/// No site yet: join with the code the manager gave (setting up a site is done on the web).
class JoinScreen extends ConsumerStatefulWidget {
  const JoinScreen({super.key});
  @override
  ConsumerState<JoinScreen> createState() => _JoinState();
}

class _JoinState extends ConsumerState<JoinScreen> {
  final _code = TextEditingController(), _block = TextEditingController(), _unit = TextEditingController();
  int _role = Role.owner;
  bool _busy = false;

  Future<void> _send() async {
    setState(() => _busy = true);
    try {
      await ref.read(apiProvider).post('/api/site-management/v1/join-requests', {
        'joinCode': _code.text.trim().toUpperCase(), 'requestedRole': _role, 'blockName': _block.text.trim().isEmpty ? null : _block.text.trim(),
        'unitNumber': _unit.text.trim(),
      });
      if (mounted) toast(context, 'İsteğiniz yöneticiye gönderildi. Onaylanınca bildirim alacaksınız.');
    } on ApiError catch (e) {
      if (mounted) toast(context, e.message, error: true);
    }
    if (mounted) setState(() => _busy = false);
  }

  @override
  Widget build(BuildContext context) {
    final s = ref.watch(sessionProvider);
    return Scaffold(
      appBar: AppBar(title: const Text('Sitenize katılın'), actions: [
        IconButton(onPressed: () async {
          // 19.12.2026: once a site is there (the request was approved), go to it instead of staying here.
          await ref.read(sessionProvider.notifier).loadSites();
          if (context.mounted && ref.read(sessionProvider).sites.isNotEmpty) context.go('/');
        }, icon: const Icon(Icons.refresh), tooltip: 'Yenile'),
        IconButton(onPressed: () => ref.read(sessionProvider.notifier).logout(), icon: const Icon(Icons.logout), tooltip: 'Çıkış'),
      ]),
      body: ListView(padding: const EdgeInsets.all(20), children: [
        Text('Merhaba ${s.firstName}. Yöneticinizin verdiği katılım kodunu yazın. Yöneticiyseniz sitenizi onalsitetakip.com üzerinden kurun.',
            style: TextStyle(color: context.c.text3)),
        const SizedBox(height: 16),
        TextField(controller: _code, textCapitalization: TextCapitalization.characters, decoration: const InputDecoration(labelText: 'Katılım kodu')),
        const SizedBox(height: 12),
        SegmentedButton<int>(segments: const [ButtonSegment(value: Role.owner, label: Text('Kat maliki')), ButtonSegment(value: Role.tenant, label: Text('Kiracı'))],
            selected: {_role}, onSelectionChanged: (v) => setState(() => _role = v.first)),
        const SizedBox(height: 12),
        Row(children: [
          Expanded(child: TextField(controller: _block, decoration: const InputDecoration(labelText: 'Blok'))),
          const SizedBox(width: 10),
          Expanded(child: TextField(controller: _unit, decoration: const InputDecoration(labelText: 'Daire no'))),
        ]),
        const SizedBox(height: 16),
        FilledButton.icon(onPressed: _busy ? null : _send, icon: const Icon(Icons.send_rounded), label: const Text('Katılım isteği gönder')),
      ]),
    );
  }
}
