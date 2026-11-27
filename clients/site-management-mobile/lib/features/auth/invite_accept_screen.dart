import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../core/auth/session_provider.dart';
import '../../core/widgets/sm_widgets.dart';

class InviteAcceptScreen extends ConsumerStatefulWidget {
  const InviteAcceptScreen({super.key, required this.token});
  final String token;

  @override
  ConsumerState<InviteAcceptScreen> createState() => _InviteAcceptScreenState();
}

class _InviteAcceptScreenState extends ConsumerState<InviteAcceptScreen> {
  Map<String, dynamic>? _preview;
  bool _loading = true;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final p = await ref.read(sessionProvider.notifier).previewInvitation(widget.token);
    if (!mounted) return;
    setState(() {
      _preview = p;
      _loading = false;
    });
  }

  Future<void> _accept() async {
    final ok = await ref.read(sessionProvider.notifier).acceptInvitation(widget.token);
    if (!mounted) return;
    if (ok) {
      showSmToast(context, 'Davet kabul edildi!');
      context.go('/onboarding');
    } else {
      showSmToast(context, 'Davet kabul edilemedi.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final session = ref.watch(sessionProvider);
    final isValid = _preview?['isValid'] == true;
    final propertyName = (_preview?['propertyName'] as String?) ?? 'Site Yönetimi';
    final maskedEmail = (_preview?['maskedEmail'] as String?) ?? '';

    return Scaffold(
      appBar: AppBar(title: const Text('Site Daveti')),
      body: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(20),
          child: Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: _loading
                  ? const Center(child: CircularProgressIndicator())
                  : Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Icon(isValid ? Icons.mark_email_unread_rounded : Icons.error_outline_rounded,
                            size: 48, color: Theme.of(context).colorScheme.primary),
                        const SizedBox(height: 12),
                        Text(isValid ? '$propertyName Daveti' : 'Davet Geçersiz',
                            textAlign: TextAlign.center, style: Theme.of(context).textTheme.titleLarge),
                        const SizedBox(height: 8),
                        Text(
                          isValid
                              ? '$maskedEmail adresi için bu siteye davet edildiniz.'
                              : ((_preview?['error'] as String?) ?? 'Davet linki iptal edilmiş veya süresi dolmuş.'),
                          textAlign: TextAlign.center,
                        ),
                        const SizedBox(height: 20),
                        if (isValid && session.isAuthenticated)
                          FilledButton(onPressed: _accept, child: const Text('Daveti Kabul Et'))
                        else if (isValid) ...[
                          FilledButton(
                            onPressed: () => context.go('/register?invite=${widget.token}'),
                            child: const Text('Bu Davetle Hesap Oluştur'),
                          ),
                          const SizedBox(height: 8),
                          OutlinedButton(
                            onPressed: () => context.go('/login'),
                            child: const Text('Zaten Hesabım Var, Giriş Yap'),
                          ),
                        ] else
                          OutlinedButton(onPressed: () => context.go('/login'), child: const Text('Giriş Ekranına Dön')),
                      ],
                    ),
            ),
          ),
        ),
      ),
    );
  }
}
