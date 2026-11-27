import 'package:flutter/material.dart';
import 'package:flutter_animate/flutter_animate.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../core/auth/session_provider.dart';
import '../../core/theme/sm_theme.dart';
import '../../core/widgets/sm_widgets.dart';

class LoginScreen extends ConsumerStatefulWidget {
  const LoginScreen({super.key});

  @override
  ConsumerState<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends ConsumerState<LoginScreen> {
  final _emailCtrl = TextEditingController();
  final _passCtrl = TextEditingController();
  bool _loading = false;

  @override
  void dispose() {
    _emailCtrl.dispose();
    _passCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    setState(() => _loading = true);
    await ref.read(sessionProvider.notifier).login(_emailCtrl.text, _passCtrl.text);
    if (!mounted) return;
    setState(() => _loading = false);
    final s = ref.read(sessionProvider);
    if (!s.isProfileCompleted) {
      context.go('/onboarding');
    } else if (s.hasActiveMembership) {
      context.go('/app');
    } else {
      context.go('/onboarding/join');
    }
  }

  @override
  Widget build(BuildContext context) {
    final mode = ref.watch(themeModeProvider);
    final isDark = mode == ThemeMode.dark;

    return Scaffold(
      body: SafeArea(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(20),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                mainAxisAlignment: MainAxisAlignment.spaceBetween,
                children: [
                  Row(
                    children: [
                      Container(
                        width: 44,
                        height: 44,
                        decoration: BoxDecoration(
                          gradient: const LinearGradient(colors: [SmColors.brandLight, SmColors.accentLight]),
                          borderRadius: BorderRadius.circular(14),
                        ),
                        alignment: Alignment.center,
                        child: const Text('SY', style: TextStyle(color: Colors.white, fontWeight: FontWeight.w900, fontSize: 16)),
                      ),
                      const SizedBox(width: 12),
                      Text('Site Yönetimi', style: Theme.of(context).textTheme.titleLarge),
                    ],
                  ),
                  IconButton.outlined(
                    onPressed: () {
                      ref.read(themeModeProvider.notifier).state = isDark ? ThemeMode.light : ThemeMode.dark;
                    },
                    icon: Icon(isDark ? Icons.light_mode_rounded : Icons.dark_mode_rounded),
                    tooltip: isDark ? 'Açık Mod' : 'Koyu Mod',
                  ),
                ],
              ),
              const SizedBox(height: 28),
              Text('Tek Uygulama,\nTüm Roller', style: Theme.of(context).textTheme.headlineMedium).animate().fadeIn().slideY(begin: 0.1),
              const SizedBox(height: 6),
              Text('Bina Yöneticisi, Denetmen, Mülk Sahibi ve Kiracı olarak güvenle giriş yapın.', style: Theme.of(context).textTheme.bodyMedium),
              const SizedBox(height: 24),
              Card(
                child: Padding(
                  padding: const EdgeInsets.all(20),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      TextField(
                        controller: _emailCtrl,
                        keyboardType: TextInputType.emailAddress,
                        decoration: const InputDecoration(labelText: 'E-posta Adresi', prefixIcon: Icon(Icons.mail_outline_rounded)),
                      ),
                      const SizedBox(height: 14),
                      TextField(
                        controller: _passCtrl,
                        obscureText: true,
                        decoration: const InputDecoration(labelText: 'Şifre', prefixIcon: Icon(Icons.lock_outline_rounded)),
                      ),
                      const SizedBox(height: 18),
                      FilledButton(
                        onPressed: _loading ? null : _submit,
                        child: Text(_loading ? 'Giriş yapılıyor…' : 'Giriş Yap'),
                      ),
                      const SizedBox(height: 8),
                      Row(
                        mainAxisAlignment: MainAxisAlignment.spaceBetween,
                        children: [
                          TextButton(
                            onPressed: () => context.push('/forgot-password'),
                            child: const Text('Şifremi Unuttum'),
                          ),
                          TextButton(
                            onPressed: () => context.push('/register'),
                            child: const Text('Hesap Oluştur'),
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ).animate().fadeIn(delay: 100.ms).slideY(begin: 0.08),
              const SizedBox(height: 22),
              Text('Hızlı Rol Önizlemesi', style: Theme.of(context).textTheme.titleMedium),
              const SizedBox(height: 10),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: SmUserRole.values.map((role) {
                  return ActionChip(
                    avatar: Icon(role.icon, size: 18, color: Theme.of(context).colorScheme.primary),
                    label: Text(role.label, style: const TextStyle(fontWeight: FontWeight.w700)),
                    onPressed: () {
                      ref.read(sessionProvider.notifier).enterPreview(role);
                      showSmToast(context, '${role.label} görünümü açıldı.');
                      context.go('/app');
                    },
                  );
                }).toList(),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
