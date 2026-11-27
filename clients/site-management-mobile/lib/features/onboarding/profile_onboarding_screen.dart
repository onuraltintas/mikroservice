import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../core/auth/session_provider.dart';
import '../../core/widgets/sm_widgets.dart';

class ProfileOnboardingScreen extends ConsumerStatefulWidget {
  const ProfileOnboardingScreen({super.key});

  @override
  ConsumerState<ProfileOnboardingScreen> createState() => _ProfileOnboardingScreenState();
}

class _ProfileOnboardingScreenState extends ConsumerState<ProfileOnboardingScreen> {
  final _nameCtrl = TextEditingController();
  final _phoneCtrl = TextEditingController();
  bool _kvkkAccepted = false;

  @override
  void dispose() {
    _nameCtrl.dispose();
    _phoneCtrl.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    if (_nameCtrl.text.trim().isEmpty || !_kvkkAccepted) return;
    await ref.read(sessionProvider.notifier).completeProfile(fullName: _nameCtrl.text, phone: _phoneCtrl.text);
    if (!mounted) return;
    final hasMembership = ref.read(sessionProvider).hasActiveMembership;
    showSmToast(context, hasMembership ? 'Profiliniz kaydedildi; davetiniz bağlandı.' : 'Profiliniz kaydedildi; sitenize katılabilirsiniz.');
    context.go(hasMembership ? '/app' : '/onboarding/join');
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('İlk Giriş · Profil Tamamlama')),
      body: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(20),
          child: Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Hoş Geldiniz!', style: Theme.of(context).textTheme.headlineMedium),
                  const SizedBox(height: 6),
                  Text(
                    'Profil bilgilerinizi ve KVKK onayınızı tamamlayın. E-postanıza tanımlı bir Denetmen veya Sakin daveti varsa otomatik bağlanacaktır.',
                    style: Theme.of(context).textTheme.bodyMedium,
                  ),
                  const SizedBox(height: 20),
                  TextField(
                    controller: _nameCtrl,
                    decoration: const InputDecoration(labelText: 'Ad Soyad *', prefixIcon: Icon(Icons.person_outline_rounded)),
                  ),
                  const SizedBox(height: 14),
                  TextField(
                    controller: _phoneCtrl,
                    keyboardType: TextInputType.phone,
                    decoration: const InputDecoration(labelText: 'Telefon Numarası', prefixIcon: Icon(Icons.phone_outlined)),
                  ),
                  const SizedBox(height: 14),
                  CheckboxListTile(
                    value: _kvkkAccepted,
                    onChanged: (v) => setState(() => _kvkkAccepted = v ?? false),
                    contentPadding: EdgeInsets.zero,
                    controlAffinity: ListTileControlAffinity.leading,
                    title: const Text(
                      'KVKK Aydınlatma Metni\'ni okudum; kişisel verilerimin KMK kapsamında işlenmesini onaylıyorum.',
                      style: TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
                    ),
                  ),
                  const SizedBox(height: 16),
                  FilledButton(
                    onPressed: _kvkkAccepted ? _save : null,
                    child: const Text('Profili Tamamla ve Devam Et'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }
}
