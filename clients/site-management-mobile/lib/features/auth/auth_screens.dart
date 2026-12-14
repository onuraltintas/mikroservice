import 'package:flutter/material.dart';
import 'package:flutter_animate/flutter_animate.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../app/theme.dart';
import '../../core/api.dart';
import '../../core/prefs.dart';
import '../../core/session.dart';
import '../../ui/widgets.dart';

class BrandMark extends StatelessWidget {
  const BrandMark({super.key, this.size = 56});
  final double size;
  @override
  Widget build(BuildContext context) => Container(
        width: size, height: size,
        decoration: BoxDecoration(
          gradient: const LinearGradient(colors: [Color(0xFF14B8A6), Color(0xFF0F766E)], begin: Alignment.topLeft, end: Alignment.bottomRight),
          borderRadius: BorderRadius.circular(size * .28)),
        child: Icon(Icons.home_work_rounded, color: Colors.white, size: size * .5));
}

class _AuthScaffold extends StatelessWidget {
  const _AuthScaffold({required this.title, this.subtitle, required this.children});
  final String title;
  final String? subtitle;
  final List<Widget> children;
  @override
  Widget build(BuildContext context) => Scaffold(
        body: SafeArea(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.all(24),
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 440),
                child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                  const Align(alignment: Alignment.centerLeft, child: BrandMark()).animate().fadeIn().slideY(begin: .2),
                  const SizedBox(height: 20),
                  Text(title, style: Theme.of(context).textTheme.headlineMedium),
                  if (subtitle != null) Padding(padding: const EdgeInsets.only(top: 6), child: Text(subtitle!, style: TextStyle(color: context.c.text3))),
                  const SizedBox(height: 24),
                  ...children,
                ].animate(interval: 40.ms).fadeIn(duration: 250.ms)),
              ),
            ),
          ),
        ),
      );
}

class LoginScreen extends ConsumerStatefulWidget {
  const LoginScreen({super.key, this.invite});
  final String? invite;
  @override
  ConsumerState<LoginScreen> createState() => _LoginState();
}

class _LoginState extends ConsumerState<LoginScreen> {
  final _email = TextEditingController(), _pw = TextEditingController();
  bool _busy = false, _show = false, _unverified = false, _resending = false;
  String? _error;

  Future<void> _submit() async {
    setState(() { _busy = true; _error = null; _unverified = false; });
    try {
      await ref.read(sessionProvider.notifier).login(_email.text, _pw.text);
      if (mounted && widget.invite != null) context.go('/davet/${widget.invite}');
    } on ApiError catch (e) {
      // 07.12.2026: an unverified account gets its own message and a button to send the link again.
      final unverified = e.code == 'Auth.EmailNotConfirmed';
      setState(() {
        _busy = false;
        _unverified = unverified;
        _error = unverified ? e.message : e.status == 400 || e.status == 401 ? 'E-posta ya da şifre hatalı.' : e.message;
      });
    }
  }

  Future<void> _resend() async {
    setState(() => _resending = true);
    try {
      await ref.read(sessionProvider.notifier).resendVerification(_email.text);
      if (mounted) toast(context, 'Doğrulama bağlantısı e-posta adresinize gönderildi.');
    } on ApiError {
      if (mounted) toast(context, 'Birkaç dakika sonra tekrar deneyin.');
    } finally {
      if (mounted) setState(() => _resending = false);
    }
  }

  @override
  Widget build(BuildContext context) => _AuthScaffold(title: 'OnAl Site Takip', subtitle: 'Hesabınızla giriş yapın.', children: [
        TextField(controller: _email, keyboardType: TextInputType.emailAddress, autofillHints: const [AutofillHints.email], decoration: const InputDecoration(labelText: 'E-posta')),
        const SizedBox(height: 12),
        TextField(controller: _pw, obscureText: !_show, autofillHints: const [AutofillHints.password], onSubmitted: (_) => _submit(),
            decoration: InputDecoration(labelText: 'Şifre', suffixIcon: IconButton(onPressed: () => setState(() => _show = !_show),
                icon: Icon(_show ? Icons.visibility_off : Icons.visibility), tooltip: _show ? 'Şifreyi gizle' : 'Şifreyi göster'))),
        Align(alignment: Alignment.centerRight, child: TextButton(onPressed: () => context.push('/sifremi-unuttum'), child: const Text('Şifremi unuttum'))),
        if (_error != null) Padding(padding: const EdgeInsets.only(bottom: 12), child: Text(_error!, style: TextStyle(color: context.c.danger, fontWeight: FontWeight.w600))),
        if (_unverified) Padding(padding: const EdgeInsets.only(bottom: 12), child: OutlinedButton.icon(onPressed: _resending ? null : _resend,
            icon: const Icon(Icons.send_outlined), label: const Text('Doğrulama bağlantısını yeniden gönder'))),
        FilledButton.icon(onPressed: _busy ? null : _submit, icon: _busy ? const SizedBox.square(dimension: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.login),
            label: const Text('Giriş yap')),
        const SizedBox(height: 12),
        OutlinedButton(onPressed: () => context.push(widget.invite == null ? '/kayit' : '/kayit?invite=${widget.invite}'), child: const Text('Yeni hesap oluştur')),
      ]);
}

class RegisterScreen extends ConsumerStatefulWidget {
  const RegisterScreen({super.key, this.invite});
  final String? invite;
  @override
  ConsumerState<RegisterScreen> createState() => _RegisterState();
}

class _RegisterState extends ConsumerState<RegisterScreen> {
  final _first = TextEditingController(), _last = TextEditingController(), _email = TextEditingController(), _phone = TextEditingController(), _pw = TextEditingController(), _pw2 = TextEditingController();
  bool _kvkk = false, _busy = false, _sent = false, _show = false;
  String? _error;

  Future<void> _submit() async {
    final pw = _pw.text;
    if (pw.length < 8 || !pw.contains(RegExp(r'[A-ZÇĞİÖŞÜ]')) || !pw.contains(RegExp(r'[a-zçğıöşü]')) || !pw.contains(RegExp(r'\d'))) {
      setState(() => _error = 'Şifre en az 8 karakter olmalı; büyük harf, küçük harf ve rakam içermeli.');
      return;
    }
    if (_pw2.text != pw) { setState(() => _error = 'Şifreler birbiriyle aynı değil.'); return; }
    setState(() { _busy = true; _error = null; });
    try {
      final verify = await ref.read(sessionProvider.notifier).register(first: _first.text, last: _last.text, email: _email.text, password: pw, phone: _phone.text, invite: widget.invite);
      if (!mounted) return;
      if (verify) { setState(() => _sent = true); } else { toast(context, 'Hesabınız hazır, giriş yapın.'); context.go('/giris'); }
    } on ApiError catch (e) {
      setState(() { _busy = false; _error = e.message; });
    }
  }

  @override
  Widget build(BuildContext context) {
    if (_sent) {
      return _AuthScaffold(title: 'E-postanızı kontrol edin', subtitle: '${_email.text} adresine bir doğrulama bağlantısı gönderdik. Doğruladıktan sonra giriş yapın.',
          children: [FilledButton(onPressed: () => context.go('/giris'), child: const Text('Girişe dön'))]);
    }
    return _AuthScaffold(title: 'Hesap oluşturun', subtitle: widget.invite != null ? 'Davetle katılıyorsunuz.' : '30 gün ücretsiz deneyin.', children: [
      Row(children: [
        Expanded(child: TextField(controller: _first, decoration: const InputDecoration(labelText: 'Ad'))),
        const SizedBox(width: 10),
        Expanded(child: TextField(controller: _last, decoration: const InputDecoration(labelText: 'Soyad'))),
      ]),
      const SizedBox(height: 12),
      TextField(controller: _email, keyboardType: TextInputType.emailAddress, decoration: const InputDecoration(labelText: 'E-posta')),
      const SizedBox(height: 12),
      TextField(controller: _phone, keyboardType: TextInputType.phone, decoration: const InputDecoration(labelText: 'Cep telefonu (isteğe bağlı)')),
      const SizedBox(height: 12),
      TextField(controller: _pw, obscureText: !_show, autofillHints: const [AutofillHints.newPassword], onChanged: (_) => setState(() {}),
          decoration: InputDecoration(labelText: 'Şifre', helperText: 'En az 8 karakter; büyük-küçük harf ve rakam',
              suffixIcon: IconButton(onPressed: () => setState(() => _show = !_show), icon: Icon(_show ? Icons.visibility_off : Icons.visibility),
                  tooltip: _show ? 'Şifreyi gizle' : 'Şifreyi göster'))),
      const SizedBox(height: 12),
      TextField(controller: _pw2, obscureText: !_show, autofillHints: const [AutofillHints.newPassword], onChanged: (_) => setState(() {}),
          decoration: InputDecoration(labelText: 'Şifre (tekrar)',
              errorText: _pw2.text.isNotEmpty && _pw2.text != _pw.text ? 'Şifreler birbiriyle aynı değil.' : null)),
      CheckboxListTile(value: _kvkk, onChanged: (v) => setState(() => _kvkk = v ?? false), contentPadding: EdgeInsets.zero, controlAffinity: ListTileControlAffinity.leading,
          title: const Text('KVKK aydınlatma metnini okudum, kullanım koşullarını kabul ediyorum.', style: TextStyle(fontSize: 14))),
      if (_error != null) Padding(padding: const EdgeInsets.only(bottom: 12), child: Text(_error!, style: TextStyle(color: context.c.danger, fontWeight: FontWeight.w600))),
      FilledButton(onPressed: _busy || !_kvkk ? null : _submit, child: const Text('Hesabımı oluştur')),
    ]);
  }
}

class ForgotScreen extends ConsumerStatefulWidget {
  const ForgotScreen({super.key});
  @override
  ConsumerState<ForgotScreen> createState() => _ForgotState();
}

class _ForgotState extends ConsumerState<ForgotScreen> {
  final _email = TextEditingController();
  bool _sent = false;
  @override
  Widget build(BuildContext context) => _AuthScaffold(
        title: _sent ? 'Bağlantı gönderildi' : 'Şifremi unuttum',
        subtitle: _sent ? 'Bu adresle bir hesap varsa şifre yenileme bağlantısı birkaç dakika içinde gelecek.' : 'E-posta adresinize yenileme bağlantısı gönderelim.',
        children: [
          if (!_sent) ...[
            TextField(controller: _email, keyboardType: TextInputType.emailAddress, decoration: const InputDecoration(labelText: 'E-posta')),
            const SizedBox(height: 16),
            FilledButton(onPressed: () async { try { await ref.read(sessionProvider.notifier).forgot(_email.text); } catch (_) {} setState(() => _sent = true); },
                child: const Text('Bağlantı gönder')),
          ],
          TextButton(onPressed: () => context.go('/giris'), child: const Text('Girişe dön')),
        ]);
}

class InviteScreen extends ConsumerStatefulWidget {
  const InviteScreen({super.key, required this.token});
  final String token;
  @override
  ConsumerState<InviteScreen> createState() => _InviteState();
}

class _InviteState extends ConsumerState<InviteScreen> {
  late final Future<Json> _preview = ref.read(apiProvider).get('/api/site-management/v1/public/invitations/${widget.token}/preview').then((v) => v as Json);
  bool _busy = false;

  Future<void> _accept() async {
    setState(() => _busy = true);
    try {
      final r = await ref.read(apiProvider).post('/api/site-management/v1/invitations/${widget.token}/accept') as Json;
      final s = ref.read(sessionProvider.notifier);
      await s.loadSites();
      await s.select(r['propertyId'] as String);
      if (mounted) { toast(context, 'Siteye katıldınız.'); context.go('/'); }
    } on ApiError catch (e) {
      if (mounted) { setState(() => _busy = false); toast(context, e.message, error: true); }
    }
  }

  @override
  Widget build(BuildContext context) {
    final signedIn = ref.watch(sessionProvider).signedIn;
    return FutureBuilder<Json>(
      future: _preview,
      builder: (context, s) {
        if (!s.hasData && !s.hasError) return const Scaffold(body: Center(child: CircularProgressIndicator()));
        final p = s.data;
        if (p == null || p['isValid'] != true) {
          return _AuthScaffold(title: 'Davet geçersiz', subtitle: (p?['error'] as String?) ?? 'Davetin süresi dolmuş ya da iptal edilmiş.',
              children: [FilledButton(onPressed: () => context.go('/'), child: const Text('Devam'))]);
        }
        final role = Role.labels[p['role']] ?? 'üye';
        return _AuthScaffold(title: p['propertyName'] as String, subtitle: '${p['maskedEmail']} için $role daveti.', children: [
          if (signedIn) FilledButton.icon(onPressed: _busy ? null : _accept, icon: const Icon(Icons.meeting_room_rounded), label: const Text('Daveti kabul et'))
          else ...[
            FilledButton(onPressed: () => context.go('/kayit?invite=${widget.token}'), child: const Text('Hesap açıp katıl')),
            const SizedBox(height: 10),
            OutlinedButton(onPressed: () => context.go('/giris?invite=${widget.token}'), child: const Text('Hesabım var, giriş yap')),
          ],
        ]);
      },
    );
  }
}

/// 15.12.2026: the verification link of the e-mail, opened in the app.
class ConfirmEmailScreen extends ConsumerStatefulWidget {
  const ConfirmEmailScreen({super.key, required this.userId, required this.token});
  final String userId, token;
  @override
  ConsumerState<ConfirmEmailScreen> createState() => _ConfirmEmailState();
}

class _ConfirmEmailState extends ConsumerState<ConfirmEmailScreen> {
  String? _error;
  bool _done = false;

  @override
  void initState() {
    super.initState();
    if (widget.userId.isEmpty || widget.token.isEmpty) { _error = 'Bağlantı eksik. E-postadaki bağlantıyı yeniden açın.'; return; }
    ref.read(sessionProvider.notifier).confirmEmail(widget.userId, widget.token).then((_) {
      if (mounted) setState(() => _done = true);
    }).catchError((Object e) {
      if (mounted) setState(() => _error = e is ApiError ? e.message : 'Doğrulanamadı.');
    });
  }

  @override
  Widget build(BuildContext context) => _AuthScaffold(
        title: _done ? 'E-postanız doğrulandı' : _error != null ? 'Doğrulanamadı' : 'Doğrulanıyor…',
        subtitle: _done ? 'Artık giriş yapabilirsiniz.' : _error,
        children: [
          if (!_done && _error == null) const Center(child: CircularProgressIndicator()),
          if (_done || _error != null) FilledButton(onPressed: () => context.go('/giris'), child: const Text('Girişe git')),
        ],
      );
}

/// 15.12.2026: the password reset link of the e-mail, opened in the app.
class ResetPasswordScreen extends ConsumerStatefulWidget {
  const ResetPasswordScreen({super.key, required this.email, required this.token});
  final String email, token;
  @override
  ConsumerState<ResetPasswordScreen> createState() => _ResetPasswordState();
}

class _ResetPasswordState extends ConsumerState<ResetPasswordScreen> {
  final _pw = TextEditingController(), _pw2 = TextEditingController();
  bool _busy = false, _show = false, _done = false;
  String? _error;

  @override
  void dispose() { _pw.dispose(); _pw2.dispose(); super.dispose(); }

  static bool strong(String p) => p.length >= 8 && p.contains(RegExp(r'[A-Z]')) && p.contains(RegExp(r'[a-z]')) && p.contains(RegExp(r'[0-9]'));

  Future<void> _submit() async {
    if (!strong(_pw.text)) { setState(() => _error = 'Şifre en az 8 karakter olmalı; büyük harf, küçük harf ve rakam içermeli.'); return; }
    if (_pw.text != _pw2.text) { setState(() => _error = 'Şifreler birbiriyle aynı değil.'); return; }
    setState(() { _busy = true; _error = null; });
    try {
      await ref.read(sessionProvider.notifier).resetPassword(widget.email, widget.token, _pw.text);
      if (mounted) setState(() => _done = true);
    } on ApiError catch (e) {
      if (mounted) setState(() { _busy = false; _error = e.message; });
    }
  }

  @override
  Widget build(BuildContext context) {
    if (widget.email.isEmpty || widget.token.isEmpty) {
      return _AuthScaffold(title: 'Bağlantı eksik', subtitle: 'E-postadaki bağlantıyı yeniden açın ya da yeni bağlantı isteyin.',
          children: [FilledButton(onPressed: () => context.go('/sifremi-unuttum'), child: const Text('Yeni bağlantı iste'))]);
    }
    if (_done) {
      return _AuthScaffold(title: 'Şifreniz değişti', subtitle: 'Yeni şifrenizle giriş yapabilirsiniz.',
          children: [FilledButton(onPressed: () => context.go('/giris'), child: const Text('Girişe git'))]);
    }
    return _AuthScaffold(title: 'Yeni şifre', subtitle: widget.email, children: [
      TextField(controller: _pw, obscureText: !_show, autofillHints: const [AutofillHints.newPassword], onChanged: (_) => setState(() {}),
          decoration: InputDecoration(labelText: 'Yeni şifre', helperText: 'En az 8 karakter; büyük-küçük harf ve rakam',
              suffixIcon: IconButton(onPressed: () => setState(() => _show = !_show), icon: Icon(_show ? Icons.visibility_off : Icons.visibility),
                  tooltip: _show ? 'Şifreyi gizle' : 'Şifreyi göster'))),
      const SizedBox(height: 12),
      TextField(controller: _pw2, obscureText: !_show, autofillHints: const [AutofillHints.newPassword], onChanged: (_) => setState(() {}),
          onSubmitted: (_) => _submit(),
          decoration: InputDecoration(labelText: 'Yeni şifre (tekrar)',
              errorText: _pw2.text.isNotEmpty && _pw2.text != _pw.text ? 'Şifreler birbiriyle aynı değil.' : null)),
      if (_error != null) Padding(padding: const EdgeInsets.only(top: 12), child: Text(_error!, style: TextStyle(color: context.c.danger))),
      const SizedBox(height: 16),
      FilledButton(onPressed: _busy ? null : _submit, child: _busy
          ? const SizedBox.square(dimension: 18, child: CircularProgressIndicator(strokeWidth: 2)) : const Text('Şifreyi kaydet')),
    ]);
  }
}

/// 15.12.2026: three short pages on first launch, the last one asking for notifications with the reason.
class IntroScreen extends ConsumerStatefulWidget {
  const IntroScreen({super.key});
  @override
  ConsumerState<IntroScreen> createState() => _IntroState();
}

class _IntroState extends ConsumerState<IntroScreen> {
  final _pages = PageController();
  int _i = 0;
  static const _items = [
    (Icons.account_balance_wallet_rounded, 'Borcunuzu görün, hemen ödeyin', 'Aidat, ısınma ve diğer borçlar tek yerde. Kartla ya da havaleyle ödeyin, makbuzunuzu saklayın.'),
    (Icons.build_rounded, 'Talebinizi fotoğrafla bildirin', 'Arıza ya da isteğinizi yönetime iletin; ne zaman ele alındığını buradan takip edin.'),
    (Icons.notifications_active_rounded, 'Son ödeme gününü kaçırmayın', 'Yeni borç, son ödeme günü ve ödeme onayı için bildirim gönderelim. İzni bir sonraki adımda telefonunuz soracak.'),
  ];

  @override
  void dispose() { _pages.dispose(); super.dispose(); }

  Future<void> _finish() async {
    await ref.read(prefsProvider.notifier).markIntroSeen();
    if (mounted) context.go('/giris');
  }

  @override
  Widget build(BuildContext context) => Scaffold(
        body: SafeArea(child: Column(children: [
          Align(alignment: Alignment.centerRight, child: TextButton(onPressed: _finish, child: const Text('Geç'))),
          Expanded(child: PageView(controller: _pages, onPageChanged: (i) => setState(() => _i = i), children: [
            for (final (icon, title, text) in _items) Padding(padding: const EdgeInsets.all(32), child: Column(mainAxisAlignment: MainAxisAlignment.center, children: [
              Container(width: 96, height: 96, decoration: BoxDecoration(color: context.c.brandSoft, borderRadius: BorderRadius.circular(28)),
                  child: Icon(icon, size: 48, color: context.c.brandStrong)),
              const SizedBox(height: 28),
              Text(title, textAlign: TextAlign.center, style: Theme.of(context).textTheme.headlineSmall),
              const SizedBox(height: 12),
              Text(text, textAlign: TextAlign.center, style: TextStyle(color: context.c.text2, fontSize: 16, height: 1.5)),
            ])),
          ])),
          Row(mainAxisAlignment: MainAxisAlignment.center, children: [
            for (var n = 0; n < _items.length; n++) AnimatedContainer(duration: const Duration(milliseconds: 200), margin: const EdgeInsets.all(4),
                width: n == _i ? 22 : 8, height: 8, decoration: BoxDecoration(color: n == _i ? context.c.brand : context.c.border, borderRadius: BorderRadius.circular(4))),
          ]),
          Padding(padding: const EdgeInsets.all(24), child: SizedBox(width: double.infinity, child: FilledButton(
            onPressed: () => _i < _items.length - 1 ? _pages.nextPage(duration: const Duration(milliseconds: 250), curve: Curves.easeOut) : _finish(),
            child: Text(_i < _items.length - 1 ? 'Devam' : 'Başlayalım')))),
        ])),
      );
}
