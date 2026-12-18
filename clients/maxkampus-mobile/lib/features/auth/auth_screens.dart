import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

class _AuthPage extends StatelessWidget {
  const _AuthPage({required this.title, required this.text, required this.children});
  final String title, text;
  final List<Widget> children;
  @override
  Widget build(BuildContext context) => Scaffold(body: SafeArea(child: Center(child: SingleChildScrollView(
      padding: const EdgeInsets.all(24),
      child: ConstrainedBox(constraints: const BoxConstraints(maxWidth: 440), child: AutofillGroup(child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            const Align(alignment: Alignment.centerLeft, child: BrandMark()),
            const SizedBox(height: 20),
            Semantics(header: true, child: Text(title, style: Theme.of(context).textTheme.headlineMedium)),
            const SizedBox(height: 6),
            Text(text, style: TextStyle(color: context.colors.text2)),
            const SizedBox(height: 24),
            ...children,
          ])))))));
}

bool looksLikeEmail(String value) => RegExp(r'^[^\s@]+@[^\s@]+\.[^\s@]+$').hasMatch(value.trim());

class SignInScreen extends ConsumerStatefulWidget {
  const SignInScreen({super.key});
  @override
  ConsumerState<SignInScreen> createState() => _SignInState();
}

class _SignInState extends ConsumerState<SignInScreen> {
  final _email = TextEditingController(), _password = TextEditingController(), _code = TextEditingController();
  bool _busy = false, _show = false, _unverified = false, _wrong = false, _recovery = false;
  String? _error, _challenge;

  @override
  void dispose() {
    _email.dispose(); _password.dispose(); _code.dispose();
    super.dispose();
  }

  Future<void> _run(Future<void> Function() work) async {
    if (_busy) return;
    FocusScope.of(context).unfocus();
    setState(() { _busy = true; _error = null; _unverified = false; _wrong = false; });
    try {
      await work();
    } on ApiError catch (e) {
      if (mounted) setState(() { _error = e.message; _unverified = e.code == 'Auth.EmailNotConfirmed'; _wrong = e.code == 'Auth.InvalidCredentials'; });
    } catch (_) {
      if (mounted) setState(() => _error = 'Bir sorun oluştu. Tekrar deneyin.');
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _signIn() async {
    if (!looksLikeEmail(_email.text) || _password.text.isEmpty) {
      setState(() => _error = looksLikeEmail(_email.text) ? 'Şifrenizi yazın.' : 'E-posta adresinizi kontrol edin.');
      return;
    }
    await _run(() async {
      final step = await ref.read(sessionProvider.notifier).signIn(_email.text, _password.text);
      TextInput.finishAutofillContext();
      if (step is NeedsCode && mounted) setState(() { _challenge = step.challenge; _code.clear(); _recovery = false; });
    });
  }

  Future<void> _verify() => _run(() async {
    if (_code.text.trim().length < 6) throw const ApiError('Kodun tamamını yazın.');
    await ref.read(sessionProvider.notifier).verifyCode(_challenge!, _code.text, recovery: _recovery);
  });

  Future<void> _resend() => _run(() async {
    await ref.read(sessionProvider.notifier).resendVerification(_email.text);
    if (mounted) toast(context, 'Doğrulama bağlantısı e-posta adresinize gönderildi.');
  });

  @override
  Widget build(BuildContext context) {
    if (_challenge != null) return _codeStep();
    final notice = _error ?? ref.watch(sessionProvider.select((s) => s.notice));
    return _AuthPage(title: 'maxkampüs veli girişi', text: 'maxkampus.com’daki veli hesabınızla giriş yapın.', children: [
      TextField(controller: _email, keyboardType: TextInputType.emailAddress, autocorrect: false, textInputAction: TextInputAction.next,
          autofillHints: const [AutofillHints.username, AutofillHints.email], decoration: const InputDecoration(labelText: 'E-posta')),
      const SizedBox(height: 12),
      TextField(controller: _password, obscureText: !_show, autocorrect: false, enableSuggestions: false, textInputAction: TextInputAction.done,
          autofillHints: const [AutofillHints.password], onSubmitted: (_) => _signIn(),
          decoration: InputDecoration(labelText: 'Şifre', suffixIcon: IconButton(onPressed: () => setState(() => _show = !_show),
              icon: Icon(_show ? Icons.visibility_off_outlined : Icons.visibility_outlined), tooltip: _show ? 'Şifreyi gizle' : 'Şifreyi göster'))),
      Align(alignment: Alignment.centerRight, child: TextButton(onPressed: () => context.push('/sifremi-unuttum'), child: const Text('Şifremi unuttum'))),
      if (notice != null) ...[ErrorNote(notice), const SizedBox(height: 12)],
      if (_wrong) ...[
        Text('Google ile kaydolduysanız önce “Şifremi unuttum” ile bir şifre belirleyin.', style: TextStyle(color: context.colors.text2)),
        const SizedBox(height: 12),
      ],
      if (_unverified) ...[
        OutlinedButton(onPressed: _busy ? null : _resend, child: const Text('Doğrulama bağlantısını yeniden gönder')),
        const SizedBox(height: 12),
      ],
      BusyButton(label: 'Giriş yap', busy: _busy, onPressed: _signIn),
    ]);
  }

  Widget _codeStep() => _AuthPage(
      title: 'Doğrulama kodu', text: _recovery ? 'Sakladığınız kurtarma kodlarından birini yazın.' : 'Doğrulama uygulamanızdaki 6 haneli kodu yazın.', children: [
        TextField(key: ValueKey(_recovery), controller: _code, autofocus: true, autocorrect: false, keyboardType: _recovery ? TextInputType.text : TextInputType.number,
            autofillHints: _recovery ? null : const [AutofillHints.oneTimeCode],
            inputFormatters: _recovery ? null : [FilteringTextInputFormatter.digitsOnly, LengthLimitingTextInputFormatter(6)],
            onSubmitted: (_) => _verify(), decoration: InputDecoration(labelText: _recovery ? 'Kurtarma kodu' : 'Kod')),
        const SizedBox(height: 12),
        if (_error != null) ...[ErrorNote(_error!), const SizedBox(height: 12)],
        BusyButton(label: 'Doğrula', busy: _busy, onPressed: _verify),
        const SizedBox(height: 4),
        TextButton(onPressed: () => setState(() { _recovery = !_recovery; _code.clear(); _error = null; }),
            child: Text(_recovery ? 'Doğrulama uygulamasını kullan' : 'Kurtarma kodu kullan')),
        TextButton(onPressed: () => setState(() { _challenge = null; _error = null; _password.clear(); }), child: const Text('Girişe dön')),
      ]);
}

class ForgotPasswordScreen extends ConsumerStatefulWidget {
  const ForgotPasswordScreen({super.key});
  @override
  ConsumerState<ForgotPasswordScreen> createState() => _ForgotState();
}

class _ForgotState extends ConsumerState<ForgotPasswordScreen> {
  final _email = TextEditingController();
  bool _busy = false, _sent = false;
  String? _error;

  @override
  void dispose() {
    _email.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    if (_busy) return;
    if (!looksLikeEmail(_email.text)) {
      setState(() => _error = 'E-posta adresinizi kontrol edin.');
      return;
    }
    setState(() { _busy = true; _error = null; });
    try {
      await ref.read(sessionProvider.notifier).forgotPassword(_email.text);
      if (mounted) setState(() => _sent = true);
    } on ApiError catch (e) {
      if (mounted) setState(() => _error = e.message);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => _AuthPage(
      title: _sent ? 'E-postanızı kontrol edin' : 'Şifremi unuttum',
      text: _sent ? 'Bu adresle bir hesap varsa şifre yenileme bağlantısı birkaç dakika içinde gelir. Yeni şifrenizi belirledikten sonra buradan giriş yapın.'
          : 'E-posta adresinizi yazın, şifrenizi yenilemeniz için bağlantı gönderelim.',
      children: [
        if (!_sent) ...[
          TextField(controller: _email, keyboardType: TextInputType.emailAddress, autocorrect: false, autofillHints: const [AutofillHints.email],
              onSubmitted: (_) => _send(), decoration: const InputDecoration(labelText: 'E-posta')),
          const SizedBox(height: 12),
          if (_error != null) ...[ErrorNote(_error!), const SizedBox(height: 12)],
          BusyButton(label: 'Bağlantı gönder', busy: _busy, onPressed: _send),
          const SizedBox(height: 4),
        ],
        TextButton(onPressed: () => context.go('/giris'), child: const Text('Girişe dön')),
      ]);
}
