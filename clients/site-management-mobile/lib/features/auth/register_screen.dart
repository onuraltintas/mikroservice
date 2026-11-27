import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../core/auth/session_provider.dart';
import '../../core/widgets/sm_widgets.dart';

class RegisterScreen extends ConsumerStatefulWidget {
  const RegisterScreen({super.key, this.inviteToken});
  final String? inviteToken;

  @override
  ConsumerState<RegisterScreen> createState() => _RegisterScreenState();
}

class _RegisterScreenState extends ConsumerState<RegisterScreen> {
  final _firstNameCtrl = TextEditingController();
  final _lastNameCtrl = TextEditingController();
  final _emailCtrl = TextEditingController();
  final _phoneCtrl = TextEditingController();
  final _passCtrl = TextEditingController();
  final _passConfirmCtrl = TextEditingController();

  bool _acceptKvkk = false;
  bool _loading = false;
  bool _verificationSent = false;
  String? _error;

  @override
  void dispose() {
    _firstNameCtrl.dispose();
    _lastNameCtrl.dispose();
    _emailCtrl.dispose();
    _phoneCtrl.dispose();
    _passCtrl.dispose();
    _passConfirmCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    setState(() => _error = null);
    if (_firstNameCtrl.text.trim().isEmpty || _lastNameCtrl.text.trim().isEmpty || _emailCtrl.text.trim().isEmpty) {
      setState(() => _error = 'Ad, soyad ve e-posta alanları zorunludur.');
      return;
    }
    if (_passCtrl.text.length < 8) {
      setState(() => _error = 'Şifre en az 8 karakter olmalıdır.');
      return;
    }
    if (_passCtrl.text != _passConfirmCtrl.text) {
      setState(() => _error = 'Şifreler eşleşmiyor.');
      return;
    }
    if (!_acceptKvkk) {
      setState(() => _error = 'Devam etmek için KVKK onayı zorunludur.');
      return;
    }

    setState(() => _loading = true);
    final res = await ref.read(sessionProvider.notifier).register(
          firstName: _firstNameCtrl.text,
          lastName: _lastNameCtrl.text,
          email: _emailCtrl.text,
          password: _passCtrl.text,
          phone: _phoneCtrl.text,
          inviteToken: widget.inviteToken,
          acceptKvkk: _acceptKvkk,
        );
    if (!mounted) return;
    setState(() => _loading = false);

    if (!res.ok) {
      setState(() => _error = res.error ?? 'Kayıt başarısız.');
      return;
    }

    if (!res.verificationRequired) {
      showSmToast(context, 'Hesabınız davetinizle doğrulandı! Giriş yapabilirsiniz.');
      context.go('/login');
    } else {
      setState(() => _verificationSent = true);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Site Yönetimi Kayıt')),
      body: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(20),
          child: _verificationSent
              ? Card(
                  child: Padding(
                    padding: const EdgeInsets.all(24),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Icon(Icons.mark_email_read_rounded, size: 52, color: Theme.of(context).colorScheme.primary),
                        const SizedBox(height: 16),
                        Text('E-posta Doğrulaması Gönderildi',
                            textAlign: TextAlign.center, style: Theme.of(context).textTheme.titleLarge),
                        const SizedBox(height: 8),
                        Text(
                          '${_emailCtrl.text.trim()} adresine doğrulama bağlantısı gönderdik. Onayladıktan sonra giriş yapabilirsiniz.',
                          textAlign: TextAlign.center,
                        ),
                        const SizedBox(height: 20),
                        FilledButton(onPressed: () => context.go('/login'), child: const Text('Giriş Ekranına Dön')),
                      ],
                    ),
                  ),
                )
              : Card(
                  child: Padding(
                    padding: const EdgeInsets.all(20),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Text('Hesap Oluştur', style: Theme.of(context).textTheme.headlineSmall),
                        const SizedBox(height: 4),
                        Text(
                          'Bu hesap yalnızca Site Yönetimi uygulaması içindir. Kayıt sonrası sitenize katılabilir veya yeni bina kurabilirsiniz.',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        if (widget.inviteToken != null && widget.inviteToken!.isNotEmpty) ...[
                          const SizedBox(height: 12),
                          Container(
                            padding: const EdgeInsets.all(12),
                            decoration: BoxDecoration(
                              color: Theme.of(context).colorScheme.primary.withValues(alpha: 0.1),
                              borderRadius: BorderRadius.circular(12),
                            ),
                            child: Text(
                              'Davet kodu (${widget.inviteToken}) algılandı. Davet edilen e-postanızla kayıt olursanız ek e-posta doğrulamasına gerek kalmaz.',
                              style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w600),
                            ),
                          ),
                        ],
                        if (_error != null) ...[
                          const SizedBox(height: 12),
                          Text(_error!, style: TextStyle(color: Theme.of(context).colorScheme.error, fontWeight: FontWeight.w700)),
                        ],
                        const SizedBox(height: 16),
                        Row(
                          children: [
                            Expanded(
                              child: TextField(
                                controller: _firstNameCtrl,
                                decoration: const InputDecoration(labelText: 'Ad *'),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: TextField(
                                controller: _lastNameCtrl,
                                decoration: const InputDecoration(labelText: 'Soyad *'),
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: _emailCtrl,
                          keyboardType: TextInputType.emailAddress,
                          decoration: const InputDecoration(labelText: 'E-posta *', prefixIcon: Icon(Icons.mail_outline_rounded)),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: _phoneCtrl,
                          keyboardType: TextInputType.phone,
                          decoration: const InputDecoration(labelText: 'Telefon (Opsiyonel)', prefixIcon: Icon(Icons.phone_outlined)),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: _passCtrl,
                          obscureText: true,
                          decoration: const InputDecoration(labelText: 'Şifre (En az 8 karakter) *', prefixIcon: Icon(Icons.lock_outline_rounded)),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: _passConfirmCtrl,
                          obscureText: true,
                          decoration: const InputDecoration(labelText: 'Şifre Tekrar *', prefixIcon: Icon(Icons.lock_reset_rounded)),
                        ),
                        const SizedBox(height: 10),
                        CheckboxListTile(
                          value: _acceptKvkk,
                          onChanged: (v) => setState(() => _acceptKvkk = v ?? false),
                          contentPadding: EdgeInsets.zero,
                          controlAffinity: ListTileControlAffinity.leading,
                          title: const Text(
                            'KVKK Aydınlatma Metni\'ni okudum ve yalnızca Site Yönetimi kapsamında işlenmesini onaylıyorum.',
                            style: TextStyle(fontSize: 12, fontWeight: FontWeight.w600),
                          ),
                        ),
                        const SizedBox(height: 14),
                        FilledButton(
                          onPressed: _loading ? null : _submit,
                          child: Text(_loading ? 'Kaydediliyor…' : 'Kaydol'),
                        ),
                        const SizedBox(height: 8),
                        TextButton(
                          onPressed: () => context.go('/login'),
                          child: const Text('Zaten hesabınız var mı? Giriş Yap'),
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
